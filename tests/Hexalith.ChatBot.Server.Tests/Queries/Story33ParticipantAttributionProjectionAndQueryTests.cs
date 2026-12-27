using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using System.Text.Json;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Adapters.Parties;
using Hexalith.ChatBot.Server.Association.Participants;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Tests.Projections;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Commands;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Queries;

/// <summary>
/// Story 3.3 independent server acceptance tests for the participant concern of FR22 (AC1, AC3, AC4, AC5, AC7).
/// Covers aggregate event metadata (zero copied display labels), projection stores with partial-write repair,
/// post-authorization owner-context display reads, stale/unavailable/redacted/unauthorized handling,
/// telemetry identity suppression, and real ChatBotClient HTTP deserialization.
/// </summary>
public sealed class Story33ParticipantAttributionProjectionAndQueryTests
{
    private const string Tenant = "tenant-story33";
    private const string ProjectId = "project-alpha";
    private const string ResolutionId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FB1";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5F33";
    private const string PartyId = "tenant-story33:parties:party-001";
    private static readonly string SenderSlotId = new('A', 64);
    private static readonly string RecipientSlotId = new('C', 64);
    private static readonly string Fingerprint = new('B', 64);
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 6, 15, 9, 30, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public static void AggregateEventsShouldCarrySourceRoleOriginAndOwnerVersionWithoutDisplayLabels()
    {
        ParticipantResolutionObservation observation = new(
            "worker-intake-01",
            BaseTimeUtc,
            "tenant-policy-v2",
            new string('D', 64),
            CorrelationId);
        ResolveMailboxMessageParticipants command = new(
            ResolutionId,
            IntakeId,
            "controlled-mailbox-001",
            [
                new MailboxParticipantSourceReference(SenderSlotId, "sender", $"mailbox-slot:{SenderSlotId}", Fingerprint),
                new MailboxParticipantSourceReference(RecipientSlotId, "recipient", $"mailbox-slot:{RecipientSlotId}", Fingerprint),
            ],
            [
                new ResolvedMailboxParticipantReference(
                    SenderSlotId,
                    PartyId,
                    Tenant,
                    $"mailbox-slot:{SenderSlotId}",
                    Fingerprint,
                    ParticipantResolutionStatus.Resolved,
                    MailboxPartyResolutionState.ResolvedInternal,
                    "owner-revision-17",
                    "owner-proof-17"),
            ],
            [
                new UnresolvedMailboxParticipantEvidence(
                    RecipientSlotId,
                    $"mailbox-slot:{RecipientSlotId}",
                    Fingerprint,
                    ParticipantResolutionBlockedReason.NotFound,
                    ParticipantResolutionMetadata.UnresolvedReviewActions),
            ],
            ParticipantResolutionMetadata.Kernel,
            ExpectedRevision: 0,
            Observation: observation);

        CommandEnvelope envelope = new(
            MessageId: "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            TenantId: Tenant,
            Domain: ChatBotEventStore.DomainName,
            AggregateId: ResolutionId,
            CommandType: typeof(ResolveMailboxMessageParticipants).FullName!,
            Payload: [],
            CorrelationId: CorrelationId,
            CausationId: null,
            UserId: "worker-intake-01",
            Extensions: new Dictionary<string, string>(StringComparer.Ordinal) { ["surfaceOrigin"] = "worker" });

        Hexalith.EventStore.Contracts.Results.DomainResult result = GovernedOperationAggregate.Handle(command, state: null, envelope);
        result.IsSuccess.ShouldBeTrue();
        result.Events.Count.ShouldBe(2);

        MailboxParticipantResolved resolved = result.Events[0].ShouldBeOfType<MailboxParticipantResolved>();
        resolved.PartyId.ShouldBe(PartyId);
        resolved.ParticipantType.ShouldBe(MailboxPartyResolutionState.ResolvedInternal);
        resolved.SourceRole.ShouldBe("sender");
        resolved.SurfaceOrigin.ShouldBe("worker");
        resolved.PartyOwnerVersion.ShouldBe("owner-revision-17");

        string resolvedJson = JsonSerializer.Serialize(resolved, WebJson);
        resolvedJson.ShouldNotContain("Alice");
        resolvedJson.ShouldNotContain("@");

        MailboxParticipantUnresolved unresolved = result.Events[1].ShouldBeOfType<MailboxParticipantUnresolved>();
        unresolved.SourceRole.ShouldBe("recipient");
        unresolved.SurfaceOrigin.ShouldBe("worker");
        unresolved.Reason.ShouldBe(ParticipantResolutionBlockedReason.NotFound);

        // Role survives disposition and resume through aggregate state replay.
        GovernedOperationState state = new();
        state.Apply(resolved);
        state.Apply(unresolved);
        state.FindParticipantSlot(ResolutionId, RecipientSlotId).ShouldNotBeNull().SourceRole.ShouldBe("recipient");

        CommandEnvelope uiEnvelope = envelope with
        {
            MessageId = "01ARZ3NDEKTSV4RRFFQ69G5FB2",
            UserId = "reviewer-01",
            Extensions = new Dictionary<string, string>(StringComparer.Ordinal) { ["surfaceOrigin"] = "ui" },
        };
        Hexalith.EventStore.Contracts.Results.DomainResult quarantined = GovernedOperationAggregate.Handle(
            new MarkParticipantResolutionDisposition(
                ResolutionId,
                IntakeId,
                ResolutionId,
                RecipientSlotId,
                ExpectedRevision: 2,
                ParticipantResolutionStatus.Quarantined,
                ParticipantResolutionBlockedReason.AmbiguousMatch),
            state,
            uiEnvelope);
        quarantined.IsSuccess.ShouldBeTrue();
        ParticipantResolutionDispositioned disposition = quarantined.Events.ShouldHaveSingleItem().ShouldBeOfType<ParticipantResolutionDispositioned>();
        disposition.SourceRole.ShouldBe("recipient");
        disposition.SurfaceOrigin.ShouldBe("ui");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParticipantProjectionShouldPreserveAttributionMetadataWithoutCopyingOwnerDisplayNames(bool useReadModelStore)
    {
        RecordingChangePublisher publisher = new();
        FixedClock clock = new(BaseTimeUtc.AddSeconds(20));
        IProjectConversationProjectionStore conversationStore = useReadModelStore
            ? new ReadModelProjectConversationProjectionStore(new InMemoryTestReadModelStore(), publisher, clock)
            : new InMemoryProjectConversationProjectionStore(publisher, clock);
        InMemoryParticipantResolutionProjectionStore resolutionStore = new();
        RecordingParticipantDisplayDirectory directory = new(new ParticipantDisplaySnapshot(
            ProjectConversationParticipantDisplayKind.InternalParticipant,
            "Alice Owner Display Name",
            ParticipantDisplayState.Available,
            SourceEvidenceFreshness.Fresh,
            BaseTimeUtc.AddMinutes(1)));
        ParticipantResolutionProjectionHandler participantHandler = new(resolutionStore, clock, directory, conversationStore);
        AssociationProjectionHandler associationHandler = new(new InMemoryAssociationProjectionStore(), clock, conversationStore);

        _ = await associationHandler.HandleAsync(AssociatedNotification(sourceVersion: 2), TestContext.Current.CancellationToken);

        PublishedParticipantResolutionEvent published = ParticipantResolutionProjectionTests.PublishedResolved(3) with
        {
            TenantId = Tenant,
            PartyTenantId = Tenant,
            ResolutionId = ResolutionId,
            AggregateId = ResolutionId,
            IntakeId = IntakeId,
            SourceParticipantId = SenderSlotId,
            PartyId = PartyId,
            SourceRole = "sender",
            SurfaceOrigin = "worker",
            PartyOwnerVersion = "owner-revision-17",
        };
        ParticipantResolutionNotification notification = ParticipantResolutionProjectionTranslator
            .TryCreateNotification(published)
            .ShouldNotBeNull();

        (await participantHandler.HandleAsync(notification, TestContext.Current.CancellationToken))
            .ShouldBe(ParticipantResolutionProjectionHandler.ProjectionOutcome.Applied);

        // Projection handler must NEVER copy owner display labels into persisted read models.
        directory.CallCount.ShouldBe(0);

        ProjectConversationPage page = await conversationStore.ReadPageAsync(Tenant, ProjectId, null, 25, TestContext.Current.CancellationToken);
        ProjectConversationItemView item = page.Items.Single(static row => row.Kind == ProjectConversationItemKind.Participant);
        item.PartyId.ShouldBe(PartyId);
        item.ParticipantDisplayKind.ShouldBe(ProjectConversationParticipantDisplayKind.InternalParticipant);
        item.ParticipantSourceRole.ShouldBe("sender");
        item.ParticipantOrigin.ShouldBe("worker");
        item.SurfaceOrigin.ShouldBe("worker");
        item.ParticipantResolutionVersion.ShouldBe("owner-revision-17");
        item.SourceProvenance.ShouldBe(ParticipantResolutionView.MailboxSourceProvenance);
        item.ParticipantRedactionState.ShouldBe(ParticipantResolutionView.MetadataOnlyRedactionState);
        item.ActorLabel.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReadModelStoreShouldRepairInterruptedParticipantIndexWriteOnRedelivery()
    {
        FaultInjectingReadModelStore readModelStore = new();
        RecordingChangePublisher publisher = new();
        FixedClock clock = new(BaseTimeUtc.AddSeconds(20));
        ReadModelProjectConversationProjectionStore store = new(readModelStore, publisher, clock);
        AssociationProjectionHandler associationHandler = new(new InMemoryAssociationProjectionStore(), clock, store);

        _ = await associationHandler.HandleAsync(AssociatedNotification(sourceVersion: 2), TestContext.Current.CancellationToken);

        ParticipantResolutionView participant = ResolvedParticipantView(sourceVersion: 3, role: "sender", origin: "worker");
        readModelStore.FailOnceKeyContains = ":index";

        _ = await Should.ThrowAsync<InvalidOperationException>(
            () => store.UpsertParticipantResolutionAsync(participant, TestContext.Current.CancellationToken));

        // Redelivery of the exact same version must repair the missing project index entry.
        await store.UpsertParticipantResolutionAsync(participant, TestContext.Current.CancellationToken);

        ProjectConversationPage page = await store.ReadPageAsync(Tenant, ProjectId, null, 25, TestContext.Current.CancellationToken);
        ProjectConversationItemView item = page.Items.Single(static row => row.Kind == ProjectConversationItemKind.Participant);
        item.PartyId.ShouldBe(PartyId);
        item.ParticipantSourceRole.ShouldBe("sender");
        item.ParticipantOrigin.ShouldBe("worker");
        item.ParticipantResolutionVersion.ShouldBe("owner-revision-17");
    }

    [Fact]
    public async Task AuthorizedHttpReadShouldEnrichDisplayLabelFromOwnerDirectoryAndNeverCallDirectoryWhenDenied()
    {
        FixedClock clock = new(BaseTimeUtc.AddSeconds(15));
        InMemoryProjectConversationProjectionStore store = new(new RecordingChangePublisher(), clock);
        await SeedParticipantAsync(store, clock, ResolvedParticipantView(sourceVersion: 3, role: "sender", origin: "mailbox"));

        RecordingParticipantDisplayDirectory directory = new(new ParticipantDisplaySnapshot(
            ProjectConversationParticipantDisplayKind.InternalParticipant,
            "Alice <b>Example</b>",
            ParticipantDisplayState.Available,
            SourceEvidenceFreshness.Fresh,
            BaseTimeUtc.AddMinutes(2)));

        // Unauthorized caller (different project): display directory MUST NOT be called.
        using (WebApplicationFactory<Program> deniedFactory = BuildFactory(store, directory, authorizedProject: "project-other"))
        {
            HttpResponseMessage denied = await deniedFactory
                .CreateClient()
                .GetAsync($"/api/v1/projects/{ProjectId}/conversation", TestContext.Current.CancellationToken)
                .ConfigureAwait(true);

            denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            directory.CallCount.ShouldBe(0);
        }

        // Authorized caller: display directory runs post-authorization, sanitizes label, and round-trips through ChatBotClient.
        using WebApplicationFactory<Program> allowedFactory = BuildFactory(store, directory, authorizedProject: ProjectId);
        using HttpClient http = allowedFactory.CreateClient();
        ChatBotClient typedClient = new(new Hexalith.ChatBot.Client.Generated.Client(http));

        Hexalith.ChatBot.Client.Generated.ProjectConversationResponse response = await typedClient
            .GetProjectConversationAsync(ProjectId, pageSize: 25, correlationId: CorrelationId, cancellationToken: TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        directory.CallCount.ShouldBe(1);
        Hexalith.ChatBot.Client.Generated.ProjectConversationItem item = response.Items
            .Single(static row => row.Kind == Hexalith.ChatBot.Client.Generated.ProjectConversationItemKind.Participant);
        item.ActorLabel.ShouldBe("Alice Example");
        item.PartyId.ShouldBe(PartyId);
        item.ParticipantSourceRole.ShouldBe(Hexalith.ChatBot.Client.Generated.ProjectConversationItemParticipantSourceRole.Sender);
        item.ParticipantResolutionVersion.ShouldBe("owner-revision-17");
        item.ParticipantOrigin.ShouldBe("mailbox");
        item.ParticipantDisplayState.ShouldBe(Hexalith.ChatBot.Client.Generated.ParticipantDisplayState.Available);
        item.ParticipantDisplayFreshness.ShouldBe(Hexalith.ChatBot.Client.Generated.SourceEvidenceFreshness.Fresh);
        item.ParticipantAuthorityPosture.ShouldBe(Hexalith.ChatBot.Client.Generated.ProjectConversationItemParticipantAuthorityPosture.ResolvedParty);
    }

    [Theory]
    [InlineData("stale", ParticipantDisplayState.Stale, SourceEvidenceFreshness.Stale, "stale-no-authority", false, true)]
    [InlineData("unavailable", ParticipantDisplayState.Unavailable, SourceEvidenceFreshness.Stale, "stale-no-authority", false, true)]
    [InlineData("redacted", ParticipantDisplayState.Redacted, SourceEvidenceFreshness.Fresh, "restricted-no-authority", true, false)]
    [InlineData("unauthorized", ParticipantDisplayState.Unauthorized, SourceEvidenceFreshness.Expired, "restricted-no-authority", true, false)]
    public async Task StaleUnavailableRedactedAndUnauthorizedDisplayReadsShouldEnforceSafeFallbackAndSuppressTelemetryIdentity(
        string scenario,
        ParticipantDisplayState expectedState,
        SourceEvidenceFreshness expectedFreshness,
        string expectedPosture,
        bool expectPartyIdSuppressed,
        bool expectStableIdFallbackLabel)
    {
        const string secretDisplayName = "CONFIDENTIAL-PARTICIPANT-NAME";
        FixedClock clock = new(BaseTimeUtc.AddSeconds(15));
        InMemoryProjectConversationProjectionStore store = new(new RecordingChangePublisher(), clock);
        await SeedParticipantAsync(store, clock, ResolvedParticipantView(sourceVersion: 3, role: "sender", origin: "mailbox"));

        ParticipantDisplaySnapshot snapshot = scenario switch
        {
            "stale" => new ParticipantDisplaySnapshot(
                ProjectConversationParticipantDisplayKind.InternalParticipant,
                secretDisplayName,
                ParticipantDisplayState.Stale,
                SourceEvidenceFreshness.Stale,
                BaseTimeUtc.AddHours(-3)),
            "unavailable" => new ParticipantDisplaySnapshot(
                ProjectConversationParticipantDisplayKind.RestrictedParticipant,
                secretDisplayName,
                ParticipantDisplayState.Unavailable,
                SourceEvidenceFreshness.Stale,
                BaseTimeUtc.AddMinutes(1)),
            "redacted" => new ParticipantDisplaySnapshot(
                ProjectConversationParticipantDisplayKind.InternalParticipant,
                secretDisplayName,
                ParticipantDisplayState.Redacted,
                SourceEvidenceFreshness.Fresh,
                BaseTimeUtc.AddMinutes(1),
                ["display-label", "party-id", "source-role", "evidence-reference", "evidence-fingerprint"]),
            _ => new ParticipantDisplaySnapshot(
                ProjectConversationParticipantDisplayKind.RestrictedParticipant,
                secretDisplayName,
                ParticipantDisplayState.Unauthorized,
                SourceEvidenceFreshness.Expired,
                BaseTimeUtc.AddMinutes(1)),
        };

        List<string> recordedActivityTags = [];
        using ActivityListener listener = new()
        {
            ShouldListenTo = static _ => true,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == "chatbot.project_conversation.read" &&
                    string.Equals(activity.GetTagItem("chatbot.tenant")?.ToString(), Tenant, StringComparison.Ordinal))
                {
                    lock (recordedActivityTags)
                    {
                        foreach (KeyValuePair<string, object?> tag in activity.TagObjects)
                        {
                            recordedActivityTags.Add($"{tag.Key}={tag.Value}");
                        }
                    }
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        RecordingParticipantDisplayDirectory directory = new(snapshot);
        using WebApplicationFactory<Program> factory = BuildFactory(store, directory, authorizedProject: ProjectId);
        using HttpClient http = factory.CreateClient();

        HttpResponseMessage httpResponse = await http
            .GetAsync($"/api/v1/projects/{ProjectId}/conversation", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        httpResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        string rawJson = await httpResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        rawJson.ShouldNotContain(secretDisplayName);

        ChatBotClient typedClient = new(new Hexalith.ChatBot.Client.Generated.Client(http));
        Hexalith.ChatBot.Client.Generated.ProjectConversationResponse typed = await typedClient
            .GetProjectConversationAsync(ProjectId, pageSize: 25, correlationId: CorrelationId, cancellationToken: TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        Hexalith.ChatBot.Client.Generated.ProjectConversationItem item = typed.Items
            .Single(static row => row.Kind == Hexalith.ChatBot.Client.Generated.ProjectConversationItemKind.Participant);
        item.ParticipantDisplayState.ToString().ShouldBe(expectedState.ToString());
        item.ParticipantDisplayFreshness.ToString().ShouldBe(expectedFreshness.ToString());
        item.ParticipantAuthorityPosture.ShouldNotBeNull();
        rawJson.ShouldContain($"\"participantAuthorityPosture\":\"{expectedPosture}\"");

        if (expectPartyIdSuppressed)
        {
            rawJson.ShouldNotContain(PartyId);
            item.PartyId.ShouldBeNull();
            item.ParticipantSourceRole.ShouldBe(Hexalith.ChatBot.Client.Generated.ProjectConversationItemParticipantSourceRole.Redacted);
            item.ParticipantEvidenceReference.ShouldBeNull();
            item.ParticipantEvidenceFingerprint.ShouldBeNull();
        }
        else
        {
            item.PartyId.ShouldBe(PartyId);
            item.ParticipantSourceRole.ShouldBe(Hexalith.ChatBot.Client.Generated.ProjectConversationItemParticipantSourceRole.Sender);
        }

        if (expectStableIdFallbackLabel)
        {
            item.ActorLabel.ShouldBe(PartyId);
        }
        else
        {
            item.ActorLabel.ShouldBeEmpty();
        }

        string allTelemetry = string.Join(";", recordedActivityTags);
        allTelemetry.ShouldNotContain(secretDisplayName);
        allTelemetry.ShouldNotContain(PartyId);
    }

    [Fact]
    public async Task UnresolvedParticipantShouldNeverQueryDisplayDirectoryAndMustStripUnverifiedPartyId()
    {
        FixedClock clock = new(BaseTimeUtc.AddSeconds(15));
        InMemoryProjectConversationProjectionStore store = new(new RecordingChangePublisher(), clock);
        ParticipantResolutionView unresolved = new(
            Tenant,
            ResolutionId,
            IntakeId,
            "controlled-mailbox-001",
            RecipientSlotId,
            PartyId: null,
            ParticipantResolutionStatus.Unresolved,
            ParticipantResolutionBlockedReason.DirectoryDegraded,
            ParticipantResolutionMetadata.UnresolvedReviewActions,
            ProjectConversationParticipantDisplayKind.UnresolvedParticipant,
            string.Empty,
            $"mailbox-slot:{RecipientSlotId}",
            Fingerprint,
            ParticipantResolutionView.CurrentSchemaVersion,
            ParticipantResolutionView.MailboxSourceProvenance,
            ParticipantResolutionView.CurrentDerivationKernelVersion,
            ParticipantResolutionView.MetadataOnlyRedactionState,
            ParticipantResolutionView.CollaborationRetentionClass,
            SourceVersion: 4,
            CorrelationId,
            BaseTimeUtc,
            clock.UtcNow,
            SourceRole: "recipient",
            SurfaceOrigin: "mailbox");
        await SeedParticipantAsync(store, clock, unresolved);

        RecordingParticipantDisplayDirectory directory = new(new ParticipantDisplaySnapshot(
            ProjectConversationParticipantDisplayKind.InternalParticipant,
            "SHOULD-NEVER-BE-GUESSED",
            ParticipantDisplayState.Available,
            SourceEvidenceFreshness.Fresh,
            BaseTimeUtc));

        using WebApplicationFactory<Program> factory = BuildFactory(store, directory, authorizedProject: ProjectId);
        using HttpClient http = factory.CreateClient();
        ChatBotClient typedClient = new(new Hexalith.ChatBot.Client.Generated.Client(http));

        Hexalith.ChatBot.Client.Generated.ProjectConversationResponse response = await typedClient
            .GetProjectConversationAsync(ProjectId, pageSize: 25, correlationId: CorrelationId, cancellationToken: TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        directory.CallCount.ShouldBe(0);
        Hexalith.ChatBot.Client.Generated.ProjectConversationItem item = response.Items
            .Single(static row => row.Kind == Hexalith.ChatBot.Client.Generated.ProjectConversationItemKind.Participant);
        item.PartyId.ShouldBeNull();
        item.ActorLabel.ShouldBeEmpty();
        item.ParticipantStatus.ShouldBe(Hexalith.ChatBot.Client.Generated.ParticipantResolutionStatus.Unresolved);
        item.ParticipantAuthorityPosture.ShouldBe(Hexalith.ChatBot.Client.Generated.ProjectConversationItemParticipantAuthorityPosture.UnresolvedNoAuthority);
        item.ParticipantAuthorityUnavailableReason.ShouldBe("unresolved-participant");
    }

    [Fact]
    public async Task HandlerRedeliveryShouldRepairInterruptedParticipantIndexWriteAndPreserveOriginAcrossVersions()
    {
        FaultInjectingReadModelStore readModelStore = new();
        RecordingChangePublisher publisher = new();
        FixedClock clock = new(BaseTimeUtc.AddSeconds(20));
        ReadModelProjectConversationProjectionStore conversationStore = new(readModelStore, publisher, clock);
        InMemoryParticipantResolutionProjectionStore resolutionStore = new();
        ParticipantResolutionProjectionHandler participantHandler = new(
            resolutionStore,
            clock,
            new UnavailableParticipantDisplayDirectory(),
            conversationStore);
        AssociationProjectionHandler associationHandler = new(new InMemoryAssociationProjectionStore(), clock, conversationStore);

        _ = await associationHandler.HandleAsync(AssociatedNotification(sourceVersion: 2), TestContext.Current.CancellationToken);

        PublishedParticipantResolutionEvent v3 = ParticipantResolutionProjectionTests.PublishedResolved(3) with
        {
            TenantId = Tenant,
            PartyTenantId = Tenant,
            ResolutionId = ResolutionId,
            AggregateId = ResolutionId,
            IntakeId = IntakeId,
            SourceParticipantId = SenderSlotId,
            PartyId = PartyId,
            SourceRole = "sender",
            SurfaceOrigin = "workflow",
            PartyOwnerVersion = "owner-revision-17",
        };
        ParticipantResolutionNotification n3 = ParticipantResolutionProjectionTranslator.TryCreateNotification(v3).ShouldNotBeNull();
        n3.SurfaceOrigin.ShouldBe("system");

        readModelStore.FailOnceKeyContains = ":index";
        _ = await Should.ThrowAsync<InvalidOperationException>(
            () => participantHandler.HandleAsync(n3, TestContext.Current.CancellationToken));

        // Same-version redelivery through the handler must repair the interrupted project-index write.
        _ = await participantHandler.HandleAsync(n3, TestContext.Current.CancellationToken);

        // Subsequent version with absent SurfaceOrigin must preserve prior "system" origin rather than overwriting to "mailbox".
        PublishedParticipantResolutionEvent v4 = v3 with { SequenceNumber = 4, SurfaceOrigin = null };
        ParticipantResolutionNotification n4 = ParticipantResolutionProjectionTranslator.TryCreateNotification(v4).ShouldNotBeNull();
        n4.SurfaceOrigin.ShouldBeNull();
        _ = await participantHandler.HandleAsync(n4, TestContext.Current.CancellationToken);

        ProjectConversationPage page = await conversationStore.ReadPageAsync(Tenant, ProjectId, null, 25, TestContext.Current.CancellationToken);
        ProjectConversationItemView item = page.Items.Single(static row => row.Kind == ProjectConversationItemKind.Participant);
        item.ParticipantOrigin.ShouldBe("system");
        item.SurfaceOrigin.ShouldBe("system");
    }

    [Fact]
    public async Task PreRedactedProjectionAndImplicitRestrictedOrUnresolvedSnapshotsShouldFailClosedWithoutUnredacting()
    {
        FixedClock clock = new(BaseTimeUtc.AddSeconds(15));
        InMemoryProjectConversationProjectionStore preRedactedStore = new(new RecordingChangePublisher(), clock);
        ParticipantResolutionView preRedacted = ResolvedParticipantView(sourceVersion: 3, role: "sender", origin: "mailbox") with
        {
            RedactionState = "redacted",
        };
        await SeedParticipantAsync(preRedactedStore, clock, preRedacted);

        RecordingParticipantDisplayDirectory availableDirectory = new(new ParticipantDisplaySnapshot(
            ProjectConversationParticipantDisplayKind.InternalParticipant,
            "SHOULD-NEVER-UNREDACT",
            ParticipantDisplayState.Available,
            SourceEvidenceFreshness.Fresh,
            BaseTimeUtc));

        using (WebApplicationFactory<Program> factory = BuildFactory(preRedactedStore, availableDirectory, authorizedProject: ProjectId))
        {
            HttpResponseMessage resp = await factory.CreateClient()
                .GetAsync($"/api/v1/projects/{ProjectId}/conversation", TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            resp.StatusCode.ShouldBe(HttpStatusCode.OK);
            availableDirectory.CallCount.ShouldBe(0);
            string json = await resp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            json.ShouldNotContain("SHOULD-NEVER-UNREDACT");
            json.ShouldNotContain(PartyId);
        }

        // Implicit RestrictedParticipant snapshot with non-empty SafeDisplayLabel and null DisplayState must fail closed.
        InMemoryProjectConversationProjectionStore implicitStore = new(new RecordingChangePublisher(), clock);
        ParticipantResolutionView resolvedWithBlocked = ResolvedParticipantView(sourceVersion: 3, role: "sender", origin: "mailbox") with
        {
            Reason = ParticipantResolutionBlockedReason.RestrictedParty,
            AllowedReviewActions = [ParticipantReviewAction.Link],
        };
        await SeedParticipantAsync(implicitStore, clock, resolvedWithBlocked);

        RecordingParticipantDisplayDirectory implicitRestricted = new(new ParticipantDisplaySnapshot(
            ProjectConversationParticipantDisplayKind.RestrictedParticipant,
            "SPOOFED-RESTRICTED-LABEL"));

        using (WebApplicationFactory<Program> factory = BuildFactory(implicitStore, implicitRestricted, authorizedProject: ProjectId))
        {
            using HttpClient http = factory.CreateClient();
            ChatBotClient client = new(new Hexalith.ChatBot.Client.Generated.Client(http));
            Hexalith.ChatBot.Client.Generated.ProjectConversationResponse typed = await client
                .GetProjectConversationAsync(ProjectId, pageSize: 25, correlationId: CorrelationId, cancellationToken: TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            Hexalith.ChatBot.Client.Generated.ProjectConversationItem item = typed.Items
                .Single(static row => row.Kind == Hexalith.ChatBot.Client.Generated.ProjectConversationItemKind.Participant);
            item.ParticipantDisplayState.ShouldBe(Hexalith.ChatBot.Client.Generated.ParticipantDisplayState.Unauthorized);
            item.ActorLabel.ShouldBeEmpty();
            item.PartyId.ShouldBeNull();
            item.ParticipantBlockedReason.ShouldBeNull();
            item.SafeNextAction.ShouldBe("none");
        }

        // Implicit UnresolvedParticipant snapshot with non-empty SafeDisplayLabel and null DisplayState must fail closed.
        RecordingParticipantDisplayDirectory implicitUnresolved = new(new ParticipantDisplaySnapshot(
            ProjectConversationParticipantDisplayKind.UnresolvedParticipant,
            "SPOOFED-UNRESOLVED-LABEL"));

        using (WebApplicationFactory<Program> factory = BuildFactory(implicitStore, implicitUnresolved, authorizedProject: ProjectId))
        {
            using HttpClient http = factory.CreateClient();
            ChatBotClient client = new(new Hexalith.ChatBot.Client.Generated.Client(http));
            Hexalith.ChatBot.Client.Generated.ProjectConversationResponse typed = await client
                .GetProjectConversationAsync(ProjectId, pageSize: 25, correlationId: CorrelationId, cancellationToken: TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            Hexalith.ChatBot.Client.Generated.ProjectConversationItem item = typed.Items
                .Single(static row => row.Kind == Hexalith.ChatBot.Client.Generated.ProjectConversationItemKind.Participant);
            item.ParticipantDisplayState.ShouldBe(Hexalith.ChatBot.Client.Generated.ParticipantDisplayState.Unavailable);
            item.ActorLabel.ShouldBeEmpty();
            item.PartyId.ShouldBeNull();
            item.ParticipantAuthorityPosture.ShouldBe(Hexalith.ChatBot.Client.Generated.ProjectConversationItemParticipantAuthorityPosture.UnresolvedNoAuthority);
        }
    }

    private static async Task SeedParticipantAsync(
        IProjectConversationProjectionStore store,
        ISystemClock clock,
        ParticipantResolutionView participant)
    {
        AssociationProjectionHandler associationHandler = new(new InMemoryAssociationProjectionStore(), clock, store);
        _ = await associationHandler.HandleAsync(AssociatedNotification(sourceVersion: 2), TestContext.Current.CancellationToken).ConfigureAwait(false);
        await store.UpsertParticipantResolutionAsync(participant, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private static ParticipantResolutionView ResolvedParticipantView(long sourceVersion, string role, string origin)
        => new(
            Tenant,
            ResolutionId,
            IntakeId,
            "controlled-mailbox-001",
            SenderSlotId,
            PartyId,
            ParticipantResolutionStatus.Resolved,
            null,
            [],
            ProjectConversationParticipantDisplayKind.InternalParticipant,
            string.Empty,
            $"mailbox-slot:{SenderSlotId}",
            Fingerprint,
            ParticipantResolutionView.CurrentSchemaVersion,
            ParticipantResolutionView.MailboxSourceProvenance,
            ParticipantResolutionView.CurrentDerivationKernelVersion,
            ParticipantResolutionView.MetadataOnlyRedactionState,
            ParticipantResolutionView.CollaborationRetentionClass,
            sourceVersion,
            CorrelationId,
            BaseTimeUtc,
            BaseTimeUtc.AddSeconds(20),
            SourceRole: role,
            PartyOwnerVersion: "owner-revision-17",
            SurfaceOrigin: origin);

    private static AssociationNotification AssociatedNotification(long sourceVersion)
        => new(
            Tenant,
            AssociationId,
            IntakeId,
            "controlled-mailbox-001",
            "conversation-001",
            "thread-001",
            ProjectId,
            "Project Alpha",
            LifecycleState.Associated,
            AssociationScoringOutcome.AutoAssociated,
            AssociationThresholdBand.Auto,
            0.96,
            [],
            [],
            "association-thresholds.m0.default.v1",
            "association-scorer.v1",
            "metadata_only",
            "collaboration_input",
            sourceVersion,
            BaseTimeUtc,
            CorrelationId);

    private static WebApplicationFactory<Program> BuildFactory(
        IProjectConversationProjectionStore store,
        IParticipantDisplayDirectory displayDirectory,
        string authorizedProject)
        => new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                TrustedAuthorityClock clock = new() { UtcNow = BaseTimeUtc.AddMinutes(5) };
                RegressionAuthorityFixture.AddOwners(services);
                RegressionAuthorityFixture.AddSyntheticAdmission(services);
                services.RemoveAll<ISystemClock>();
                services.AddSingleton<ISystemClock>(clock);
                services.RemoveAll<IProjectConversationProjectionStore>();
                services.AddSingleton(store);
                services.RemoveAll<IParticipantDisplayDirectory>();
                services.AddSingleton(displayDirectory);
                services.AddFixturePrincipalAuthentication()
                    .AddSingleton<IStartupFilter>(new AuthorizedPrincipalStartupFilter(authorizedProject));
            }));

    private sealed class FixedClock(DateTimeOffset utcNow) : ISystemClock
    {
        public DateTimeOffset UtcNow => utcNow;
    }

    private sealed class RecordingChangePublisher : IProjectConversationChangePublisher
    {
        public int PublishCount { get; private set; }

        public Task PublishProjectConversationChangedAsync(string tenantId, CancellationToken cancellationToken = default)
        {
            PublishCount++;
            return Task.CompletedTask;
        }

        public Task PublishProjectConversationProjectionChangedAsync(
            string tenantId,
            long sourceVersion,
            string correlationId,
            CancellationToken cancellationToken = default)
        {
            PublishCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingParticipantDisplayDirectory(ParticipantDisplaySnapshot snapshot) : IParticipantDisplayDirectory
    {
        public int CallCount { get; private set; }

        public Task<ParticipantDisplaySnapshot> GetSafeDisplayAsync(
            string tenantId,
            string partyId,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(snapshot);
        }
    }

    private sealed class InMemoryTestReadModelStore : IReadModelStore
    {
        private readonly Dictionary<string, (object Value, string ETag)> _entries = new(StringComparer.Ordinal);
        private long _etag;

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(
            string storeName,
            string key,
            CancellationToken cancellationToken = default)
            where TValue : class
            => Task.FromResult(_entries.TryGetValue(key, out (object Value, string ETag) entry)
                ? new ReadModelEntry<TValue>((TValue)entry.Value, entry.ETag)
                : new ReadModelEntry<TValue>(null, null));

        public Task SaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            _entries[key] = (value, (++_etag).ToString(System.Globalization.CultureInfo.InvariantCulture));
            return Task.CompletedTask;
        }

        public Task<bool> TrySaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            string etag,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            if (_entries.TryGetValue(key, out (object Value, string ETag) existing) &&
                !string.Equals(existing.ETag, etag, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            _entries[key] = (value, (++_etag).ToString(System.Globalization.CultureInfo.InvariantCulture));
            return Task.FromResult(true);
        }
    }

    private sealed class FaultInjectingReadModelStore : IReadModelStore
    {
        private readonly InMemoryTestReadModelStore _inner = new();

        public string? FailOnceKeyContains { get; set; }

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(
            string storeName,
            string key,
            CancellationToken cancellationToken = default)
            where TValue : class
            => _inner.GetAsync<TValue>(storeName, key, cancellationToken);

        public Task SaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            if (!string.IsNullOrWhiteSpace(FailOnceKeyContains) &&
                key.Contains(FailOnceKeyContains, StringComparison.Ordinal))
            {
                FailOnceKeyContains = null;
                throw new InvalidOperationException($"Injected transient write failure for key '{key}'.");
            }

            return _inner.SaveAsync(storeName, key, value, cancellationToken);
        }

        public Task<bool> TrySaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            string etag,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            if (!string.IsNullOrWhiteSpace(FailOnceKeyContains) &&
                key.Contains(FailOnceKeyContains, StringComparison.Ordinal))
            {
                FailOnceKeyContains = null;
                throw new InvalidOperationException($"Injected transient write failure for key '{key}'.");
            }

            return _inner.TrySaveAsync(storeName, key, value, etag, cancellationToken);
        }
    }

    private sealed class AuthorizedPrincipalStartupFilter(string projectId) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            => app =>
            {
                _ = app.Use(async (context, middlewareNext) =>
                {
                    Claim[] claims =
                    [
                        new("sub", "actor-story-33"),
                        new("eventstore:tenant", Tenant),
                        new(ParticipantAuthorizationStage.ProjectOwnerClaim, projectId),
                    ];
                    context.User = RegressionAuthorityFixture.Principal(
                        new ClaimsPrincipal(new ClaimsIdentity(claims, "test")),
                        bindTenant: true);
                    await middlewareNext().ConfigureAwait(false);
                });
                next(app);
            };
    }
}
