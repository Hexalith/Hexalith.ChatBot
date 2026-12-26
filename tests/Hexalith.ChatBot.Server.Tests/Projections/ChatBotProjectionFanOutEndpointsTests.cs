using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Association.Participants;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Governance.Conversations;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.ServiceDefaults.Authentication;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using EventStoreMetadata = Hexalith.EventStore.Contracts.Events.EventMetadata;
using NestedEventStoreEnvelope = Hexalith.EventStore.Contracts.Events.EventEnvelope;
using EventStoreEnvelope = Hexalith.EventStore.Server.Events.EventEnvelope;

namespace Hexalith.ChatBot.Server.Tests.Projections;

/// <summary>
/// Verifies the single ChatBot projection subscription. Dapr.AspNetCore keeps only the first default route it finds
/// for a pub/sub topic, so the shared events topic must resolve to one fan-out route that runs every projection family.
/// </summary>
public sealed class ChatBotProjectionFanOutEndpointsTests
{
    private const string FanOutRoute = ChatBotProjectionFanOutEndpoints.FanOutRoute;
    private const string Tenant = "tenant-alpha";
    private const string ProjectId = "project-001";
    private const string NoteId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string MessageId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string ResolutionId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string SourceParticipantId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private static readonly DateTimeOffset OccurredAt = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Gets every sidecar-originated projection route: the fan-out subscription and the seven family routes.</summary>
    public static TheoryData<string> SidecarRoutes => new()
    {
        FanOutRoute,
        GovernedOperationProjectionEndpoints.GovernedNoteRecordedRoute,
        MailboxIntakeProjectionEndpoints.MailboxIntakeRoute,
        AssociationProjectionEndpoints.AssociationRoute,
        ParticipantResolutionProjectionEndpoints.ParticipantResolutionRoute,
        AiOutcomeProjectionEndpoints.AiOutcomeRecordedRoute,
        TaskIntentProjectionEndpoints.TaskIntentCapturedRoute,
        ApprovalProjectionEndpoints.ApprovalRecordedRoute,
    };

    /// <summary>
    /// The sidecar discovers exactly one subscription for the events topic, routed to the fan-out route with its
    /// dead-letter topic, plus the dead-letter drain. Before the fan-out, seven routes collided on the topic and the
    /// subscribe handler kept only the governed-operation route.
    /// </summary>
    [Fact]
    public async Task SubscriptionDiscoveryShouldRouteTheEventsTopicToOneFanOutSubscription()
    {
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken();
        using HttpClient client = factory.CreateAppChannelClient();

        using HttpResponseMessage response = await client
            .GetAsync("/dapr/subscribe", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement[] subscriptions = [.. document.RootElement.EnumerateArray()];

        JsonElement projection = subscriptions
            .Where(static subscription => Property(subscription, "topic") == ChatBotProjectionSubscriptionDefaults.Topic)
            .ShouldHaveSingleItem(json);
        Property(projection, "pubsubname").ShouldBe(ChatBotProjectionSubscriptionDefaults.PubSubName, json);
        Route(projection).ShouldBe(Route(FanOutRoute), json);
        Property(projection, "deadLetterTopic").ShouldBe(ChatBotProjectionSubscriptionDefaults.DeadLetterTopic, json);

        JsonElement drain = subscriptions
            .Where(static subscription => Property(subscription, "topic") == ChatBotProjectionSubscriptionDefaults.DeadLetterTopic)
            .ShouldHaveSingleItem(json);
        Property(drain, "pubsubname").ShouldBe(ChatBotProjectionSubscriptionDefaults.PubSubName, json);
        Route(drain).ShouldBe(Route(ChatBotDeadLetterProjectionEndpoints.DeadLetterDrainRoute), json);
        subscriptions.Length.ShouldBe(2, json);
    }

    /// <summary>
    /// Every projection route stays sidecar-guarded: a missing or forged application-channel token is refused before
    /// any projection runs.
    /// </summary>
    /// <param name="route">The projection route.</param>
    [Theory]
    [MemberData(nameof(SidecarRoutes))]
    public async Task ProjectionRoutesShouldRefuseUntrustedIngressWithoutProjecting(string route)
    {
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken();
        using HttpClient anonymous = factory.CreateClient();
        using HttpClient forged = factory.CreateClient();
        forged.DefaultRequestHeaders.Add(DaprAppChannelToken.HeaderName, "forged-app-channel-token");

        using HttpResponseMessage missing = await anonymous
            .PostAsJsonAsync(route, ProjectConversationProjectionTests.ApprovalRequestPublished(8), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage wrong = await forged
            .PostAsJsonAsync(route, ProjectConversationProjectionTests.ApprovalRequestPublished(8), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        missing.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        wrong.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ConversationItemsAsync(factory).ConfigureAwait(true)).ShouldBeEmpty();
    }

    /// <summary>
    /// A family's event delivered on the fan-out route lands once in that family's read model, the other families
    /// ignore it, and a redelivery stays idempotent.
    /// </summary>
    /// <param name="family">The projection family whose published event is delivered.</param>
    [Theory]
    [InlineData("mailbox-intake")]
    [InlineData("association")]
    [InlineData("participant-resolution")]
    [InlineData("approval")]
    [InlineData("task-intent")]
    [InlineData("ai-outcome")]
    public async Task FanOutShouldProjectEachFamilyOnceAndStayIdempotentOnReplay(string family)
    {
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken();
        using HttpClient client = factory.CreateAppChannelClient();
        object published = family switch
        {
            "mailbox-intake" => ProjectConversationProjectionTests.PublishedIntake(3),
            "association" => AssociationProjectionTests.Published(1),
            "participant-resolution" => ParticipantResolutionProjectionTests.PublishedResolved(1),
            "approval" => ProjectConversationProjectionTests.ApprovalRequestPublished(8),
            "task-intent" => TaskIntentMessagePublished(),
            _ => AiOutcomePublished(),
        };

        using HttpResponseMessage first = await client
            .PostAsJsonAsync(FanOutRoute, published, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage replay = await client
            .PostAsJsonAsync(FanOutRoute, published, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        replay.StatusCode.ShouldBe(HttpStatusCode.OK);
        IReadOnlyList<ProjectConversationItemView> items = await ConversationItemsAsync(factory).ConfigureAwait(true);
        switch (family)
        {
            case "mailbox-intake":
                ProjectConversationSourceEmailView source = (await factory.Services
                    .GetRequiredService<IProjectConversationProjectionStore>()
                    .GetSourceEmailAsync(Tenant, IntakeId, TestContext.Current.CancellationToken)
                    .ConfigureAwait(true)).ShouldNotBeNull();
                source.SourceVersion.ShouldBe(3);
                items.ShouldBeEmpty();
                break;
            case "association":
                AssociationCandidateView association = (await factory.Services
                    .GetRequiredService<IAssociationProjectionStore>()
                    .GetAsync(Tenant, AssociationId, TestContext.Current.CancellationToken)
                    .ConfigureAwait(true)).ShouldNotBeNull();
                association.SourceVersion.ShouldBe(1);
                items.ShouldHaveSingleItem().SourceVersion.ShouldBe(1);
                break;
            case "participant-resolution":
                ParticipantResolutionView participant = (await factory.Services
                    .GetRequiredService<IParticipantResolutionProjectionStore>()
                    .GetAsync(Tenant, ResolutionId, SourceParticipantId, TestContext.Current.CancellationToken)
                    .ConfigureAwait(true)).ShouldNotBeNull();
                participant.SourceVersion.ShouldBe(1);
                items.ShouldBeEmpty();
                break;
            case "approval":
                ProjectConversationItemView approval = items.ShouldHaveSingleItem();
                approval.Kind.ShouldBe(ProjectConversationItemKind.ApprovalEvent);
                approval.ApprovalId.ShouldBe("approval-001");
                approval.SourceVersion.ShouldBe(8);
                break;
            case "task-intent":
                ProjectConversationItemView message = items.ShouldHaveSingleItem();
                message.ItemId.ShouldBe("ui-message:001");
                message.SurfaceOrigin.ShouldBe("ui");
                message.SourceVersion.ShouldBe(12);
                break;
            default:
                ProjectConversationItemView outcome = items.ShouldHaveSingleItem();
                outcome.Kind.ShouldBe(ProjectConversationItemKind.AiOutcome);
                outcome.SourceVersion.ShouldBe(60);
                break;
        }
    }

    /// <summary>Both EventStore envelope shapes project concrete producer payloads idempotently.</summary>
    /// <param name="nestedMetadata">Whether EventStore metadata is nested or alongside the payload.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FanOutShouldProjectConcreteEventStorePayloadsIdempotently(bool nestedMetadata)
    {
        var sideEffects = new RecordingAssociationProjectionSideEffects();
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IAttachmentCaptureCoordinator>(sideEffects)));
        using HttpClient client = factory.CreateAppChannelClient();
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        IProjectConversationProjectionStore store = factory.Services.GetRequiredService<IProjectConversationProjectionStore>();
        PublishedMailboxIntakeEvent intake = ProjectConversationProjectionTests.PublishedIntake(3);
        PublishedAssociationEvent association = AssociationProjectionTests.Published(1);
        PublishedParticipantResolutionEvent participant = ParticipantResolutionProjectionTests.PublishedResolved(1);
        var captured = new MailboxMessageIntakeCaptured(
            intake.IntakeId!, intake.ProviderMessageId!, intake.InternetMessageId!, intake.ConversationId!, intake.ThreadId,
            intake.MailboxId!, intake.Sender!, intake.Recipients!, intake.ReceivedAtUtc, intake.SentAtUtc, intake.CreatedAtUtc,
            [new MailboxAttachmentReference("attachment-001", "summary.pdf", "application/pdf", 100)], intake.SourceTimezone, intake.SourceContext!, intake.SourceProvenance!,
            intake.DerivationKernelVersion!, intake.RedactionState!, intake.RetentionClass!, intake.SchemaVersion);
        var associated = new MailboxEmailAssociatedToProject(
            "payload-association", IntakeId, "payload-tenant", ProjectId, association.ProjectDisplayName,
            association.SourceMailboxId!, association.SourceConversationId!, association.SourceThreadId,
            [], [], association.ConfidenceScore, association.ThresholdBand, [], association.ThresholdPolicyVersion!,
            association.DerivationKernelVersion!, OccurredAt, association.RedactionState!, association.RetentionClass!,
            900, "v1", "payload-correlation");
        var resolved = new MailboxParticipantResolved(
            ResolutionId, IntakeId, SourceParticipantId, participant.PartyId!, Tenant,
            participant.EvidenceReference!, participant.EvidenceFingerprint!, participant.SourceMailboxId!,
            "mailbox", "kernel", "metadata_only", "collaboration_input", 900, "v1",
            ResolutionId, new("reviewer", OccurredAt, "policy-v2", "capture-fingerprint", CorrelationId),
            ParticipantType: Hexalith.ChatBot.Contracts.Enums.MailboxPartyResolutionState.ResolvedInternal,
            PartyOwnerVersion: "party-version-9", PartyEvidenceRef: "owner-evidence");
        var intent = new TaskIntentCaptured(new TaskIntentRecord(
            "task-intent-001", Tenant, ProjectId, "graph-message-001", "party-001", "Request review",
            ProjectConversationDetectedActionKind.RequestAction, [new("evidence-001", 0, 10, "safe-token")],
            "kernel", 0.82, OccurredAt, TaskIntentState.Captured, "v1", "captured",
            "authorized-project-conversation", "metadata_only", "collaboration_input", 900, "payload-correlation"));
        var marked = new TaskIntentDispositionMarked(
            intent.Record with { State = TaskIntentState.NotActionable },
            "not-actionable", "reviewer-001", OccurredAt, null, "audit:task-intent-001");
        AiActionApprovalRequested approvedRequest = ProjectConversationProjectionTests.ApprovalRequestPublished(8).Request! with
        {
            SourceVersion = 900,
        };
        var executed = new ApprovedAiActionExecutionSucceeded(
            new ApprovedAiActionExecutionRecord(
                "execution-001", "proposal-001", "approval-001", "Project.AppendConversationMessage",
                "allowlist.v1", "success", OccurredAt, "audit:execution-001", "available", CorrelationId, "metadata_only", "none"),
            ProjectId, "requester-001", "graph-message-001", "conversation-item-001");

        foreach (EventStoreEnvelope envelope in new[]
        {
            EventStoreDelivery(IntakeId, 3, captured),
            EventStoreDelivery(AssociationId, 1, associated),
            EventStoreDelivery(ResolutionId, 1, resolved),
            EventStoreDelivery(ProjectId, 5, intent),
            EventStoreDelivery(ProjectId, 6, marked),
            EventStoreDelivery(ProjectId, 8, approvedRequest),
            EventStoreDelivery(ProjectId, 60, executed),
            EventStoreDelivery(ProjectId, 12, TaskIntentMessagePublished().UserMessage! with { CorrelationId = "payload-correlation" }),
        })
        {
            for (int delivery = 0; delivery < 2; delivery++)
            {
                using StringContent content = CloudEventContent(envelope, nestedMetadata);
                using HttpResponseMessage response = await client.PostAsync(
                    FanOutRoute, content, TestContext.Current.CancellationToken).ConfigureAwait(true);
                response.StatusCode.ShouldBe(HttpStatusCode.OK);
            }

            if (envelope.SequenceNumber == 5)
            {
                var capturedIntent = (await store.GetTaskIntentAsync(Tenant, ProjectId, intent.Record.TaskIntentId, cancellationToken)
                    .ConfigureAwait(true)).ShouldNotBeNull();
                capturedIntent.State.ShouldBe(TaskIntentState.Captured);
                capturedIntent.CorrelationId.ShouldBe(CorrelationId);
            }
        }

        sideEffects.AttachmentCaptures.ShouldBe(0);
        (await store.GetSourceEmailAsync(Tenant, IntakeId, cancellationToken).ConfigureAwait(true))
            .ShouldNotBeNull().SourceVersion.ShouldBe(3);
        AssociationCandidateView candidate = (await factory.Services.GetRequiredService<IAssociationProjectionStore>()
            .GetAsync(Tenant, AssociationId, cancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        candidate.SourceVersion.ShouldBe(1);
        candidate.CorrelationId.ShouldBe(CorrelationId);
        (await factory.Services.GetRequiredService<IAssociationProjectionStore>()
            .GetAsync("payload-tenant", "payload-association", cancellationToken).ConfigureAwait(true)).ShouldBeNull();
        (await factory.Services.GetRequiredService<IParticipantResolutionProjectionStore>()
            .GetAsync(Tenant, ResolutionId, SourceParticipantId, cancellationToken).ConfigureAwait(true))
            .ShouldNotBeNull().SourceVersion.ShouldBe(1);
        var disposition = (await store.GetTaskIntentAsync(Tenant, ProjectId, intent.Record.TaskIntentId, cancellationToken)
            .ConfigureAwait(true)).ShouldNotBeNull();
        disposition.SourceVersion.ShouldBe(6);
        disposition.State.ShouldBe(TaskIntentState.NotActionable);
        disposition.CorrelationId.ShouldBe(CorrelationId);

        IReadOnlyList<ProjectConversationItemView> items = await ConversationItemsAsync(factory).ConfigureAwait(true);
        items.Where(item => item.Kind == ProjectConversationItemKind.ApprovalEvent)
            .ShouldHaveSingleItem().SourceVersion.ShouldBe(8);
        var message = items.Where(item => item.ItemId == "ui-message:001").ShouldHaveSingleItem();
        message.SourceVersion.ShouldBe(12);
        message.CorrelationId.ShouldBe(CorrelationId);
        items.Where(item => item.Kind == ProjectConversationItemKind.AiOutcome).Select(item => item.SourceVersion)
            .Order().ShouldBe([60L, 61L]);
    }

    /// <summary>Concrete association writes retry without rerunning the workflow side effects.</summary>
    [Fact]
    public async Task ConcreteAssociationWriteFaultShouldRedeliverWithoutWorkflowSideEffects()
    {
        var store = new FaultingAssociationProjectionStore();
        var sideEffects = new RecordingAssociationProjectionSideEffects();
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IAssociationProjectionStore>(store)
                    .AddSingleton<IAttachmentCaptureCoordinator>(sideEffects)
                    .AddSingleton<IAiActionProposalInvalidationCoordinator>(sideEffects)));
        using HttpClient client = factory.CreateAppChannelClient();
        CancellationToken token = TestContext.Current.CancellationToken;

        // Supply the existing correction view fields so this isolates delivery from propagation payload binding.
        PublishedAssociationEvent correction = AssociationProjectionTests.Published(2) with
        {
            EventTypeName = AssociationProjectionTranslator.CorrectionPropagationStartedEventType,
            CorrectionId = "correction-001",
            CorrectedProjectId = ProjectId,
        };
        EventStoreEnvelope envelope = EventStoreDelivery(AssociationId, 2, correction) with
        {
            EventTypeName = correction.EventTypeName!,
        };
        using StringContent first = CloudEventContent(envelope, nestedMetadata: true);
        using HttpResponseMessage failed = await client.PostAsync(FanOutRoute, first, token).ConfigureAwait(true);
        failed.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        (await store.GetAsync(Tenant, AssociationId, token).ConfigureAwait(true)).ShouldBeNull();

        using StringContent replay = CloudEventContent(envelope, nestedMetadata: true);
        using HttpResponseMessage redelivered = await client.PostAsync(FanOutRoute, replay, token).ConfigureAwait(true);
        redelivered.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await store.GetAsync(Tenant, AssociationId, token).ConfigureAwait(true)).ShouldNotBeNull()
            .CorrectionId.ShouldBe("correction-001");
        sideEffects.AttachmentCaptures.ShouldBe(0);
        sideEffects.ProposalInvalidations.ShouldBe(0);

        using HttpResponseMessage legacy = await client.PostAsJsonAsync(FanOutRoute, correction, token).ConfigureAwait(true);
        legacy.StatusCode.ShouldBe(HttpStatusCode.OK);
        sideEffects.AttachmentCaptures.ShouldBe(1);
        sideEffects.ProposalInvalidations.ShouldBe(1);
    }

    /// <summary>Foreign domains and unknown event types cannot use a conversation payload to project.</summary>
    [Fact]
    public async Task FanOutShouldPreserveCorrectionEvidenceThroughConcretePropagationAndReorderedDelivery()
    {
        var store = new InMemoryAssociationProjectionStore();
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IAssociationProjectionStore>(store)));
        using HttpClient client = factory.CreateAppChannelClient();
        CancellationToken token = TestContext.Current.CancellationToken;

        PublishedAssociationEvent correction = AssociationProjectionTests.Published(2) with
        {
            EventTypeName = AssociationProjectionTranslator.CorrectionAcceptedEventType,
            PriorProjectId = "prior-project",
            CorrectedProjectId = ProjectId,
            CorrectionRationale = "retained rationale",
            CorrectionRationaleRedactionState = "metadata_only",
        };
        using HttpResponseMessage accepted = await client.PostAsJsonAsync(FanOutRoute, correction, token);
        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssociationCandidateView initial = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        const string correctionId = "correction-001";
        const string workflowId = "workflow-001";
        const string storeKey = "conversation";
        DateTimeOffset timestamp = correction.Timestamp;
        object started = new MailboxAssociationCorrectionPropagationStarted(AssociationId, initial.IntakeId, Tenant,
            initial.SourceMailboxId, initial.SourceConversationId, initial.SourceThreadId, correctionId, workflowId,
            initial.PriorProjectId!, ProjectId, [storeKey], timestamp, timestamp.AddMinutes(1), "operations-admin", "wait",
            initial.RedactionState, initial.RetentionClass, 2, "v1", correction.CorrelationId!);
        object invalidated = new MailboxAssociationCorrectionStoreInvalidated(AssociationId, initial.IntakeId, Tenant,
            initial.SourceMailboxId, initial.SourceConversationId, initial.SourceThreadId, correctionId, storeKey, workflowId,
            2, initial.PriorProjectId!, ProjectId, timestamp, timestamp.AddSeconds(1), "success", null,
            initial.RedactionState, initial.RetentionClass, "v1", correction.CorrelationId!);
        object delayed = new MailboxAssociationCorrectionPropagationDelayed(AssociationId, initial.IntakeId, Tenant,
            initial.SourceMailboxId, initial.SourceConversationId, initial.SourceThreadId, correctionId, workflowId,
            2, initial.PriorProjectId!, ProjectId, timestamp.AddSeconds(2), "operations-admin", "review", "timeout",
            initial.RedactionState, initial.RetentionClass, "v1", correction.CorrelationId!);
        object completed = new MailboxAssociationCorrectionPropagationCompleted(AssociationId, initial.IntakeId, Tenant,
            initial.SourceMailboxId, initial.SourceConversationId, initial.SourceThreadId, correctionId, workflowId,
            2, initial.PriorProjectId!, ProjectId, [storeKey], timestamp.AddSeconds(3), CorrectionPropagationStatuses.Complete,
            initial.RedactionState, initial.RetentionClass, "v1", correction.CorrelationId!);

        async Task<HttpStatusCode> DeliverAsync(long version, object payload)
        {
            using StringContent content = CloudEventContent(EventStoreDelivery(AssociationId, version, payload), nestedMetadata: true);
            using HttpResponseMessage result = await client.PostAsync(FanOutRoute, content, token).ConfigureAwait(false);
            return result.StatusCode;
        }

        (await DeliverAsync(4, invalidated).ConfigureAwait(true)).ShouldBe(HttpStatusCode.InternalServerError);
        (await DeliverAsync(3, started).ConfigureAwait(true)).ShouldBe(HttpStatusCode.OK);
        (await DeliverAsync(4, invalidated).ConfigureAwait(true)).ShouldBe(HttpStatusCode.OK);
        (await DeliverAsync(5, delayed).ConfigureAwait(true)).ShouldBe(HttpStatusCode.OK);
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().PropagationStatus.ShouldBe(CorrectionPropagationStatuses.Delayed);
        (await DeliverAsync(6, completed).ConfigureAwait(true)).ShouldBe(HttpStatusCode.OK);
        (await DeliverAsync(5, delayed).ConfigureAwait(true)).ShouldBe(HttpStatusCode.OK);

        AssociationCandidateView final = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        final.SourceVersion.ShouldBe(6);
        final.PropagationStatus.ShouldBe(CorrectionPropagationStatuses.Complete);
        final.CompletedStoreKeys.ShouldBe([storeKey]);
        final.IsCorrectedContextStale.ShouldBeFalse();
        final.ThresholdPolicyVersion.ShouldBe(initial.ThresholdPolicyVersion);
        final.DerivationKernelVersion.ShouldBe(initial.DerivationKernelVersion);
        final.ConfidenceScore.ShouldBe(initial.ConfidenceScore);
        final.Candidates.Select(candidate => candidate.ProjectId).ShouldBe(initial.Candidates.Select(candidate => candidate.ProjectId));
        initial.CorrectionRationale.ShouldBeNull();
        final.CorrectionRationale.ShouldBeNull();
        final.CorrectionRationaleRedactionState.ShouldBe("metadata_only");
    }

    [Fact]
    public async Task FanOutShouldIgnoreForeignConcreteEvents()
    {
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken();
        using HttpClient client = factory.CreateAppChannelClient();
        ProjectConversationMessageAppended message = TaskIntentMessagePublished().UserMessage!;
        EventStoreEnvelope envelope = EventStoreDelivery(ProjectId, 12, message);

        foreach (EventStoreEnvelope foreign in new[]
        {
            envelope with { Domain = "foreign-domain" },
            envelope with { EventTypeName = "Foreign.MessageAppended" },
            EventStoreDelivery(ProjectId, 12, message with { TenantId = "foreign-tenant" }),
        })
        {
            using StringContent content = CloudEventContent(foreign, nestedMetadata: false);
            using HttpResponseMessage response = await client.PostAsync(
                FanOutRoute, content, TestContext.Current.CancellationToken).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await ConversationItemsAsync(factory).ConfigureAwait(true)).ShouldBeEmpty();
        (await factory.Services.GetRequiredService<IProjectConversationProjectionStore>()
            .ReadPageAsync("foreign-tenant", ProjectId, null, 25, TestContext.Current.CancellationToken)
            .ConfigureAwait(true)).Items.ShouldBeEmpty();
    }

    /// <summary>
    /// The fan-out runs the association family without its own channel comparison. The sidecar guard trims the
    /// configured token, so a padded configuration admits the delivery while the association route's untrimmed
    /// comparison refuses it; the families after association must still project.
    /// </summary>
    [Fact]
    public async Task FanOutShouldRunTheFamiliesAfterAssociationWhenTheGuardAdmitsAPaddedChannelToken()
    {
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(static builder =>
            builder.UseSetting(DaprAppChannelToken.ConfigurationKey, $"  {DaprAppChannelTestAccess.Token}  "));
        using HttpClient client = factory.CreateAppChannelClient();

        using HttpResponseMessage association = await client
            .PostAsJsonAsync(AssociationProjectionEndpoints.AssociationRoute, AssociationProjectionTests.Published(1), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage fanOut = await client
            .PostAsJsonAsync(FanOutRoute, ProjectConversationProjectionTests.ApprovalRequestPublished(8), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        association.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        fanOut.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ConversationItemsAsync(factory).ConfigureAwait(true)).ShouldHaveSingleItem().Kind.ShouldBe(ProjectConversationItemKind.ApprovalEvent);
    }

    /// <summary>
    /// A governed-operation event delivered on the fan-out route reaches the governed-operation read model, stays
    /// idempotent on redelivery, and leaves the conversation families untouched.
    /// </summary>
    [Fact]
    public async Task FanOutShouldProjectGovernedOperationEventsIdempotently()
    {
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken();
        using HttpClient client = factory.CreateAppChannelClient();

        using HttpResponseMessage first = await client
            .PostAsJsonAsync(FanOutRoute, GovernedNotePublished(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage replay = await client
            .PostAsJsonAsync(FanOutRoute, GovernedNotePublished(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        replay.StatusCode.ShouldBe(HttpStatusCode.OK);
        IGovernedOperationProjectionStore store = factory.Services.GetRequiredService<IGovernedOperationProjectionStore>();
        GovernedOperationView view = (await store.GetAsync(Tenant, NoteId, TestContext.Current.CancellationToken).ConfigureAwait(true))
            .ShouldNotBeNull();
        view.SourceVersion.ShouldBe(1);
        (await ConversationItemsAsync(factory).ConfigureAwait(true)).ShouldBeEmpty();
    }

    /// <summary>
    /// A family whose envelope cannot bind the delivered body is skipped, including the AI outcome family that binds
    /// the raw body itself, while the families that bind still project.
    /// </summary>
    [Fact]
    public async Task FanOutShouldSkipAFamilyWhoseEnvelopeCannotBind()
    {
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken();
        using HttpClient client = factory.CreateAppChannelClient();
        JsonObject body = JsonSerializer
            .SerializeToNode(ProjectConversationProjectionTests.ApprovalRequestPublished(8), JsonSerializerOptions.Web)
            .ShouldNotBeNull()
            .AsObject();

        // The mailbox-intake envelope types "sender" as a participant identity, and the AI action execution envelope
        // types "started" as an execution event, so strings cannot bind to either.
        body["sender"] = "not-a-participant-identity";
        body["started"] = "not-an-execution-event";
        using HttpResponseMessage mailbox = await client
            .PostAsJsonAsync(MailboxIntakeProjectionEndpoints.MailboxIntakeRoute, body, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage fanOut = await client
            .PostAsJsonAsync(FanOutRoute, body, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        mailbox.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        fanOut.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ConversationItemsAsync(factory).ConfigureAwait(true)).ShouldHaveSingleItem().Kind.ShouldBe(ProjectConversationItemKind.ApprovalEvent);
    }

    /// <summary>
    /// The sidecar delivers the published EventStore envelope (metadata plus base64 payload) as CloudEvent data;
    /// <c>UseCloudEvents</c> unwraps it before the fan-out parses the body, so the governed note projects.
    /// </summary>
    [Fact]
    public async Task FanOutShouldProjectTheEventStoreEnvelopeTheSidecarDeliversAsACloudEvent()
    {
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken();
        using HttpClient client = factory.CreateAppChannelClient();
        EventStoreEnvelope envelope = new(
            MessageId,
            NoteId,
            nameof(GovernedOperationAggregate),
            Tenant,
            "chatbot",
            SequenceNumber: 1,
            GlobalPosition: 1,
            OccurredAt,
            CorrelationId,
            CausationId: MessageId,
            "actor-001",
            "v1",
            GovernedOperationProjectionTranslator.GovernedNoteRecordedEventType,
            MetadataVersion: 1,
            "json",
            JsonSerializer.SerializeToUtf8Bytes(new GovernedNoteRecorded(NoteId)),
            new Dictionary<string, string>());
        JsonObject cloudEvent = new()
        {
            ["specversion"] = "1.0",
            ["id"] = MessageId,
            ["source"] = $"hexalith-eventstore/{Tenant}/chatbot",
            ["type"] = GovernedOperationProjectionTranslator.GovernedNoteRecordedEventType,
            ["datacontenttype"] = "application/json",
            ["pubsubname"] = ChatBotProjectionSubscriptionDefaults.PubSubName,
            ["topic"] = ChatBotProjectionSubscriptionDefaults.Topic,
            ["data"] = JsonSerializer.SerializeToNode(envelope, JsonSerializerOptions.Web),
        };
        using StringContent content = new(cloudEvent.ToJsonString(), Encoding.UTF8, "application/cloudevents+json");

        using HttpResponseMessage response = await client
            .PostAsync(FanOutRoute, content, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        GovernedOperationView view = (await factory.Services
            .GetRequiredService<IGovernedOperationProjectionStore>()
            .GetAsync(Tenant, NoteId, TestContext.Current.CancellationToken)
            .ConfigureAwait(true)).ShouldNotBeNull();
        view.TenantId.ShouldBe(Tenant);
        view.SourceVersion.ShouldBe(1);
    }

    /// <summary>A body that is not a JSON object is refused before any family runs.</summary>
    /// <param name="body">The raw request body.</param>
    [Theory]
    [InlineData("")]
    [InlineData("{\"tenantId\":")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    public async Task FanOutShouldRejectABodyThatIsNotAJsonObject(string body)
    {
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken();
        using HttpClient client = factory.CreateAppChannelClient();
        using StringContent content = new(body, Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client
            .PostAsync(FanOutRoute, content, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ConversationItemsAsync(factory).ConfigureAwait(true)).ShouldBeEmpty();
    }

    /// <summary>
    /// A family fault is not swallowed: the delivery fails so Dapr redelivers, and the redelivery projects once.
    /// </summary>
    [Fact]
    public async Task FanOutShouldPropagateAFamilyFaultSoDaprRedelivers()
    {
        FaultingGovernedOperationProjectionStore store = new(failures: 1);
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IGovernedOperationProjectionStore>(store)));
        using HttpClient client = factory.CreateAppChannelClient();

        using HttpResponseMessage faulted = await client
            .PostAsJsonAsync(FanOutRoute, GovernedNotePublished(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        (await store.GetAsync(Tenant, NoteId, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeNull();
        using HttpResponseMessage redelivered = await client
            .PostAsJsonAsync(FanOutRoute, GovernedNotePublished(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        faulted.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        redelivered.StatusCode.ShouldBe(HttpStatusCode.OK);
        store.SaveAttempts.ShouldBe(2);
        GovernedOperationView view = (await store.GetAsync(Tenant, NoteId, TestContext.Current.CancellationToken).ConfigureAwait(true))
            .ShouldNotBeNull();
        view.SourceVersion.ShouldBe(1);
    }

    private static EventStoreEnvelope EventStoreDelivery(string aggregateId, long sequence, object payload)
        => new(
            MessageId, aggregateId, nameof(GovernedOperationAggregate), Tenant, "chatbot", sequence, sequence,
            OccurredAt, CorrelationId, MessageId, "actor-001", "v1", payload.GetType().FullName!, 1, "json",
            JsonSerializer.SerializeToUtf8Bytes(payload, payload.GetType()), null);

    private static StringContent CloudEventContent(EventStoreEnvelope envelope, bool nestedMetadata)
    {
        JsonNode? data = nestedMetadata
            ? JsonSerializer.SerializeToNode(new NestedEventStoreEnvelope(
                new EventStoreMetadata(envelope.MessageId, envelope.AggregateId, envelope.AggregateType, envelope.TenantId,
                    envelope.Domain, envelope.SequenceNumber, envelope.GlobalPosition, envelope.Timestamp,
                    envelope.CorrelationId, envelope.CausationId, envelope.UserId, envelope.DomainServiceVersion,
                    envelope.EventTypeName, envelope.MetadataVersion, envelope.SerializationFormat),
                envelope.Payload, null))
            : JsonSerializer.SerializeToNode(envelope, JsonSerializerOptions.Web);
        JsonObject cloudEvent = new()
        {
            ["specversion"] = "1.0",
            ["id"] = envelope.MessageId,
            ["source"] = $"hexalith-eventstore/{envelope.TenantId}/{envelope.Domain}",
            ["type"] = envelope.EventTypeName,
            ["datacontenttype"] = "application/json",
            ["pubsubname"] = ChatBotProjectionSubscriptionDefaults.PubSubName,
            ["topic"] = ChatBotProjectionSubscriptionDefaults.Topic,
            ["data"] = data,
        };
        return new StringContent(cloudEvent.ToJsonString(), Encoding.UTF8, "application/cloudevents+json");
    }

    // The subscribe handler emits routes without their leading slash, which the sidecar accepts either way.
    private static string? Route(JsonElement subscription) => Route(Property(subscription, "route"));

    private static string? Route(string? route) => route?.TrimStart('/');

    private static string? Property(JsonElement element, string name)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : property.Value.GetRawText();
            }
        }

        return null;
    }

    private static async Task<IReadOnlyList<ProjectConversationItemView>> ConversationItemsAsync(WebApplicationFactory<Program> factory)
    {
        ProjectConversationPage page = await factory.Services
            .GetRequiredService<IProjectConversationProjectionStore>()
            .ReadPageAsync(Tenant, ProjectId, null, 25, TestContext.Current.CancellationToken)
            .ConfigureAwait(false);
        return page.Items;
    }

    private static PublishedGovernedOperationEvent GovernedNotePublished()
        => new(
            Tenant,
            "chatbot",
            NoteId,
            GovernedOperationProjectionTranslator.GovernedNoteRecordedEventType,
            1,
            CorrelationId,
            MessageId,
            OccurredAt);

    private static PublishedTaskIntentEvent TaskIntentMessagePublished()
        => new(
            Tenant,
            "chatbot",
            "ui-message:001",
            typeof(ProjectConversationMessageAppended).FullName,
            12,
            OccurredAt,
            CorrelationId,
            null,
            UserMessage: new ProjectConversationMessageAppended(
                Tenant,
                ProjectId,
                "ui-message:001",
                "actor-001",
                "sha256:abcdef",
                13,
                "en-US",
                OccurredAt,
                CorrelationId,
                "metadata_only",
                "collaboration_input",
                "chatbot.project-conversation-message.v1",
                9,
                "wait-for-projection"));

    private static PublishedAiOutcomeEvent AiOutcomePublished()
        => new(
            Tenant,
            AiOutcomeProjectionTranslator.AiOutcomeDomain,
            "ai-aggregate-001",
            60,
            OccurredAt,
            CorrelationId,
            ProjectId,
            AiOutcomeKind.Proposal,
            AiOutcomeStatus.Proposed,
            "ai-actor-001",
            "ai",
            ProposalId: "proposal-001",
            RequestId: "request-001",
            RequesterId: "requester-001",
            SourceConversationItemId: "decision:source:001",
            SourceMessageId: "graph-message-001",
            OperationId: "operation-001",
            RiskClass: AiActionRiskClass.ApprovalRequired,
            RiskActionClasses: ["invokes-tools", "modifies-state"],
            PolicySnapshotId: "policy-snap-001",
            PolicySnapshotVisibility: "authorized",
            ContextPackageId: "context-package-001",
            AuthorizedContextReferences: ["evidence-001", "evidence-002"],
            CommandName: "send-summary",
            CommandAllowlistVersion: "allowlist.v1",
            ApprovalId: "approval-001",
            ApprovalStatus: "approved",
            ExecutionStatus: "pending",
            AuditOperationId: "audit-op-001",
            AuditStatus: "available",
            SafeNextAction: "review-ai-action");
}
