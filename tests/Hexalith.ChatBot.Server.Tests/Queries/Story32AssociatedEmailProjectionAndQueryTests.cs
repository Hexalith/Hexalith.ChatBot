using System.Net;
using System.Security.Claims;
using System.Text.Json;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Projections;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Client.Projections;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Queries;

/// <summary>
/// Story 3.2 independent server acceptance tests for the associated-email concern of FR22 (AC1, AC2, AC5, AC7).
/// Executes strictly against email-derived entries without participant, attachment, decision, approval, failure, or AI fixtures.
/// </summary>
public sealed class Story32AssociatedEmailProjectionAndQueryTests
{
    private const string Tenant = "tenant-alpha";
    private const string ProjectId = "project-alpha";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAU";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 6, 15, 9, 30, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task EmailProjectionShouldBeIdempotentAcrossDeliveryOrdersRejectDuplicatesAndBlockOlderOverwrites(
        bool useReadModelStore,
        bool sourceArrivesFirst)
    {
        RecordingChangePublisher publisher = new();
        FixedClock clock = new(BaseTimeUtc.AddSeconds(15));
        IProjectConversationProjectionStore store = useReadModelStore
            ? new ReadModelProjectConversationProjectionStore(new InMemoryTestReadModelStore(), publisher, clock)
            : new InMemoryProjectConversationProjectionStore(publisher, clock);
        AssociationProjectionHandler handler = new(new InMemoryAssociationProjectionStore(), clock, store);

        MailboxMessageIntakeCaptured sourceV2 = IntakeEvent(
            providerMessageId: "graph-msg-v2",
            internetMessageId: "<msg-v2@contoso.test>",
            capturedAtUtc: BaseTimeUtc.AddMinutes(1),
            sourceTimezone: "Europe/Paris");
        AssociationNotification assocV4 = AssociatedNotification(sourceVersion: 4, lifecycleState: LifecycleState.Associated);

        if (sourceArrivesFirst)
        {
            (await handler.HandleAsync(sourceV2, Tenant, sourceVersion: 2, CorrelationId, TestContext.Current.CancellationToken))
                .ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
            (await handler.HandleAsync(assocV4, TestContext.Current.CancellationToken))
                .ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
        }
        else
        {
            (await handler.HandleAsync(assocV4, TestContext.Current.CancellationToken))
                .ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
            (await handler.HandleAsync(sourceV2, Tenant, sourceVersion: 2, CorrelationId, TestContext.Current.CancellationToken))
                .ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
        }

        int signalsAfterConvergence = publisher.PublishCount;
        signalsAfterConvergence.ShouldBeGreaterThan(0);

        // Duplicate source and duplicate association replays must not create a second entry or emit extra nudges.
        _ = await handler.HandleAsync(sourceV2, Tenant, sourceVersion: 2, CorrelationId, TestContext.Current.CancellationToken);
        _ = await handler.HandleAsync(assocV4, TestContext.Current.CancellationToken);
        publisher.PublishCount.ShouldBe(signalsAfterConvergence);

        // Older source event (v1) and older association event (v2) must not overwrite newer state.
        MailboxMessageIntakeCaptured olderSourceV1 = IntakeEvent(
            providerMessageId: "graph-msg-stale-v1",
            internetMessageId: "<stale-v1@contoso.test>",
            capturedAtUtc: BaseTimeUtc.AddMinutes(-10),
            sourceTimezone: "UTC");
        _ = await handler.HandleAsync(olderSourceV1, Tenant, sourceVersion: 1, CorrelationId, TestContext.Current.CancellationToken);

        AssociationNotification olderAssocV2 = AssociatedNotification(sourceVersion: 2, lifecycleState: LifecycleState.Associated) with
        {
            ConfidenceScore = 0.51,
            SourceMailboxId = "stale-mailbox",
        };
        _ = await handler.HandleAsync(olderAssocV2, TestContext.Current.CancellationToken);

        ProjectConversationPage page = await store.ReadPageAsync(Tenant, ProjectId, null, 25, TestContext.Current.CancellationToken);
        ProjectConversationItemView item = page.Items.ShouldHaveSingleItem();
        item.Kind.ShouldBe(ProjectConversationItemKind.EmailDerived);
        item.ItemId.ShouldBe(AssociationId);
        item.IntakeId.ShouldBe(IntakeId);
        item.AssociationId.ShouldBe(AssociationId);
        item.SourceEmailVersion.ShouldBe(2);
        item.SourceVersion.ShouldBe(4);
        item.SourceProviderMessageId.ShouldBe("graph-msg-v2");
        item.InternetMessageId.ShouldBe("<msg-v2@contoso.test>");
        item.SourceCapturedAtUtc.ShouldBe(BaseTimeUtc.AddMinutes(1));
        item.SourceTimezone.ShouldBe("Europe/Paris");
        item.ConfidenceScore.ShouldBe(0.96);
        item.RetentionClass.ShouldBe("collaboration_input");
        item.RedactionState.ShouldBe("metadata_only");
        item.CorrelationId.ShouldBe(CorrelationId);
    }

    [Theory]
    [InlineData(LifecycleState.NeedsReview)]
    [InlineData(LifecycleState.Deferred)]
    [InlineData(LifecycleState.Rejected)]
    public async Task NonCompletedAssociationShouldNotProjectEmailDerivedConversationEntry(LifecycleState nonCompletedState)
    {
        InMemoryProjectConversationProjectionStore store = new();
        AssociationProjectionHandler handler = new(new InMemoryAssociationProjectionStore(), new FixedClock(BaseTimeUtc), store);
        AssociationNotification notification = AssociatedNotification(sourceVersion: 2, lifecycleState: nonCompletedState) with
        {
            Outcome = AssociationScoringOutcome.CandidatesGenerated,
            ThresholdBand = AssociationThresholdBand.Ambiguous,
        };

        _ = await handler.HandleAsync(notification, TestContext.Current.CancellationToken);

        ProjectConversationPage page = await store.ReadPageAsync(Tenant, ProjectId, null, 25, TestContext.Current.CancellationToken);
        page.Items.ShouldBeEmpty();
    }

    [Fact]
    public void EmailContentSanitizerShouldStripActiveContentHiddenRedactedMarkupAndDangerousSchemes()
    {
        string hostileHtml =
            """
            <div>
              <p>Quarterly review confirmed.</p>
              <p>Budget &lt; 10k and margin &gt; 20%.</p>
              <!-- hidden-comment-secret@contoso.test -->
              <script>if (a < b) { window.__chatbotXssExecuted = true; alert('xss'); }</script>
              <style>.secret { display:none; }</style>
              <iframe src="javascript:alert(1)">iframe-secret</iframe>
              <svg onload="alert(2)"><text>svg-secret</text></svg>
              <span hidden>hidden-attribute-secret</span>
              <span aria-hidden="true">aria-hidden-secret</span>
              <div style="display: none">css-display-none-secret</div>
              <div style="visibility:hidden">css-visibility-hidden-secret</div>
              <div style="opacity:0">css-opacity-zero-secret</div>
              <span class="sr-only">sr-only-redacted-field</span>
              <span data-redacted="true">data-redacted-field</span>
              <a href="javascript:steal()" onclick="evil()">Action item list</a>
              <p>Link: data:text/html,<script>bad()</script> and data:text/html;base64,PHNjcmlwdD4= end.</p>
              <p>Next step: &lt;script&gt;bad()&lt;/script&gt; approve schedule.</p>
            </div>
            """;

        string sanitized = EmailContentSanitizer.SanitizeBody(hostileHtml, "text/html").ShouldNotBeNull();

        sanitized.ShouldContain("Quarterly review confirmed.");
        sanitized.ShouldContain("Budget < 10k and margin > 20%.");
        sanitized.ShouldContain("Action item list");
        sanitized.ShouldContain("approve schedule.");
        sanitized.ShouldNotContain("hidden-comment-secret");
        sanitized.ShouldNotContain("__chatbotXssExecuted");
        sanitized.ShouldNotContain("alert(");
        sanitized.ShouldNotContain("iframe-secret");
        sanitized.ShouldNotContain("svg-secret");
        sanitized.ShouldNotContain("hidden-attribute-secret");
        sanitized.ShouldNotContain("aria-hidden-secret");
        sanitized.ShouldNotContain("css-display-none-secret");
        sanitized.ShouldNotContain("css-visibility-hidden-secret");
        sanitized.ShouldNotContain("css-opacity-zero-secret");
        sanitized.ShouldNotContain("sr-only-redacted-field");
        sanitized.ShouldNotContain("data-redacted-field");
        sanitized.ShouldNotContain("javascript:");
        sanitized.ShouldNotContain("data:text/html");
        sanitized.ShouldNotContain("onclick");
        sanitized.ShouldNotContain("<script");

        // Plain-text business expressions containing '<' must not be truncated.
        EmailContentSanitizer.SanitizeBody("SLA < 4 hours for phase 2. Please approve.", "text/plain")
            .ShouldBe("SLA < 4 hours for phase 2. Please approve.");
        EmailContentSanitizer.SanitizeSingleLine("Budget < $50k sign-off", EmailContentSanitizer.MaxSubjectLength)
            .ShouldBe("Budget < $50k sign-off");
        EmailContentSanitizer.SanitizeBody("<script>if (a < b) { evil(); }</script><p>Visible after script.</p>", "text/html")
            .ShouldBe("Visible after script.");
    }

    [Fact]
    public async Task AuthorizedHttpReadShouldReturnSanitizedEmailContextAndNeverInvokeContentSourceWhenDenied()
    {
        InMemoryProjectConversationProjectionStore store = new();
        AssociationProjectionHandler handler = new(new InMemoryAssociationProjectionStore(), new FixedClock(BaseTimeUtc), store);
        _ = await handler.HandleAsync(
            IntakeEvent("graph-msg-live-001", "<live-001@contoso.test>", BaseTimeUtc.AddMinutes(1), "Europe/Paris"),
            Tenant,
            sourceVersion: 3,
            CorrelationId,
            TestContext.Current.CancellationToken);
        _ = await handler.HandleAsync(
            AssociatedNotification(sourceVersion: 5, lifecycleState: LifecycleState.Associated),
            TestContext.Current.CancellationToken);

        RecordingContentSource contentSource = new(new MailboxMessageContentResult(
            Available: true,
            ReasonCode: "available",
            Content: "<p>Approved kickoff notes.</p><script>evil()</script><span style=\"display:none\">SECRET-LEAK</span>",
            ContentType: "text/html; charset=utf-8",
            RedactionState: "metadata_only")
        {
            ContentState = EmailSourceContentState.Available,
            Subject = "<b>Kickoff</b> <span hidden>HIDDEN-SUBJ</span> Agenda",
            SenderDisplay = "Alice Example <script>x()</script>",
            AuthorizedRecipients = ["Project Team (to)", "Bob Reviewer (cc)"],
            Freshness = SourceEvidenceFreshness.Fresh,
            ObservedAtUtc = BaseTimeUtc.AddMinutes(2),
        });

        using WebApplicationFactory<Program> deniedFactory = BuildFactory(store, contentSource, authorizedProject: "other-project");
        HttpResponseMessage deniedResponse = await deniedFactory
            .CreateClient()
            .GetAsync($"/api/v1/projects/{ProjectId}/conversation", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        deniedResponse.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        contentSource.CallCount.ShouldBe(0);

        using WebApplicationFactory<Program> authorizedFactory = BuildFactory(store, contentSource, authorizedProject: ProjectId);
        HttpResponseMessage okResponse = await authorizedFactory
            .CreateClient()
            .GetAsync($"/api/v1/projects/{ProjectId}/conversation", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        okResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        contentSource.CallCount.ShouldBe(1);
        string rawJson = await okResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        rawJson.ShouldNotContain("SECRET-LEAK");
        rawJson.ShouldNotContain("HIDDEN-SUBJ");
        rawJson.ShouldNotContain("<script");
        rawJson.ShouldNotContain("evil()");

        ProjectConversationResponse parsed = JsonSerializer.Deserialize<ProjectConversationResponse>(rawJson, WebJson).ShouldNotBeNull();
        ProjectConversationItem email = parsed.Items.ShouldHaveSingleItem();
        email.Kind.ShouldBe(ProjectConversationItemKind.EmailDerived);
        email.SourceIntakeId.ShouldBe(IntakeId);
        email.SourceEmailVersion.ShouldBe(3);
        email.SourceVersion.ShouldBe(5);
        email.SourceCapturedAtUtc.ShouldBe(BaseTimeUtc.AddMinutes(1));
        email.SourceTimezone.ShouldBe("Europe/Paris");
        email.SourceContentState.ShouldBe(EmailSourceContentState.Available);
        email.SourceEvidenceFreshness.ShouldBe(SourceEvidenceFreshness.Fresh);
        email.SourceEvidenceObservedAtUtc.ShouldBe(BaseTimeUtc.AddMinutes(2));
        email.EmailSenderDisplay.ShouldBe("Alice Example");
        email.EmailRecipients.ShouldBe(["Project Team (to)", "Bob Reviewer (cc)"]);
        email.EmailSubjectContext.ShouldBe("Kickoff Agenda");
        email.EmailBodyContext.ShouldBe("Approved kickoff notes.");
        email.EmailContentMediaType.ShouldBe("text/html");
    }

    [Theory]
    [InlineData(EmailSourceContentState.Unauthorized, "unauthorized", true)]
    [InlineData(EmailSourceContentState.Redacted, "redacted", true)]
    [InlineData(EmailSourceContentState.AuditOnly, "audit_only", true)]
    [InlineData(EmailSourceContentState.Stale, "metadata_only", false)]
    [InlineData(EmailSourceContentState.Unavailable, "metadata_only", false)]
    public async Task RestrictedSourceStatesShouldStripContentAndSuppressSensitiveIdentifiersWhenRequired(
        EmailSourceContentState state,
        string expectedWireRedactionState,
        bool shouldSuppressSensitiveMetadata)
    {
        InMemoryProjectConversationProjectionStore store = new();
        AssociationProjectionHandler handler = new(new InMemoryAssociationProjectionStore(), new FixedClock(BaseTimeUtc), store);
        _ = await handler.HandleAsync(
            IntakeEvent("graph-sensitive-msg-999", "<sensitive-999@contoso.test>", BaseTimeUtc.AddMinutes(1), "UTC"),
            Tenant,
            sourceVersion: 2,
            CorrelationId,
            TestContext.Current.CancellationToken);
        _ = await handler.HandleAsync(
            AssociatedNotification(sourceVersion: 4, lifecycleState: LifecycleState.Associated),
            TestContext.Current.CancellationToken);

        RecordingContentSource contentSource = new(new MailboxMessageContentResult(
            Available: false,
            ReasonCode: state.ToString().ToLowerInvariant(),
            Content: "RESTRICTED-BODY-SHOULD-NEVER-LEAK",
            ContentType: "text/plain",
            RedactionState: expectedWireRedactionState)
        {
            ContentState = state,
            Subject = "RESTRICTED-SUBJECT-SHOULD-NEVER-LEAK",
            SenderDisplay = "restricted-sender@contoso.test",
            AuthorizedRecipients = ["restricted-recipient@contoso.test"],
        });

        using WebApplicationFactory<Program> factory = BuildFactory(store, contentSource, authorizedProject: ProjectId);
        HttpResponseMessage response = await factory
            .CreateClient()
            .GetAsync($"/api/v1/projects/{ProjectId}/conversation", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string rawJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        rawJson.ShouldNotContain("RESTRICTED-BODY-SHOULD-NEVER-LEAK");
        rawJson.ShouldNotContain("RESTRICTED-SUBJECT-SHOULD-NEVER-LEAK");
        rawJson.ShouldNotContain("restricted-sender@contoso.test");
        rawJson.ShouldNotContain("restricted-recipient@contoso.test");

        ProjectConversationResponse parsed = JsonSerializer.Deserialize<ProjectConversationResponse>(rawJson, WebJson).ShouldNotBeNull();
        ProjectConversationItem item = parsed.Items.ShouldHaveSingleItem();
        item.SourceContentState.ShouldBe(state);
        item.RedactionState.ShouldBe(expectedWireRedactionState);
        item.EmailSubjectContext.ShouldBeNull();
        item.EmailBodyContext.ShouldBeNull();
        item.EmailSenderDisplay.ShouldBeNull();
        item.EmailRecipients.ShouldBeNull();

        if (shouldSuppressSensitiveMetadata)
        {
            item.SourceProviderMessageId.ShouldBeNull();
            item.InternetMessageId.ShouldBeNull();
            item.SourceThreadId.ShouldBeNull();
            item.SourceIntakeId.ShouldBeNull();
            rawJson.ShouldNotContain("graph-sensitive-msg-999");
            rawJson.ShouldNotContain("sensitive-999@contoso.test");
        }
        else
        {
            item.SourceProviderMessageId.ShouldBe("graph-sensitive-msg-999");
        }

        // End-to-end typed NSwag ChatBotClient deserialization must succeed for every restricted state.
        using HttpClient typedHttp = factory.CreateClient();
        ChatBotClient typedClient = new(new Hexalith.ChatBot.Client.Generated.Client(typedHttp));
        Hexalith.ChatBot.Client.Generated.ProjectConversationResponse typedResponse = await typedClient
            .GetProjectConversationAsync(ProjectId, pageSize: 25, correlationId: CorrelationId, cancellationToken: TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        Hexalith.ChatBot.Client.Generated.ProjectConversationItem typedItem = typedResponse.Items.ShouldHaveSingleItem();
        typedItem.EmailSubjectContext.ShouldBeNull();
        typedItem.EmailBodyContext.ShouldBeNull();
    }

    [Fact]
    public async Task ReadModelStoreShouldRepairInterruptedIndexAndSourceEnrichmentOnRedelivery()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FaultInjectingReadModelStore backingStore = new();
        RecordingChangePublisher publisher = new();
        FixedClock clock = new(BaseTimeUtc);
        ReadModelProjectConversationProjectionStore store = new(backingStore, publisher, clock);
        AssociationProjectionHandler handler = new(new InMemoryAssociationProjectionStore(), clock, store);

        // Fail on the project-index write after itemKey was already persisted.
        backingStore.FailOnceKeyContains = ":index";
        await Should.ThrowAsync<InvalidOperationException>(() =>
            handler.HandleAsync(AssociatedNotification(sourceVersion: 4, lifecycleState: LifecycleState.Associated), ct));

        // Redelivery of the exact same event must repair the missing index so the item is readable.
        _ = await handler.HandleAsync(AssociatedNotification(sourceVersion: 4, lifecycleState: LifecycleState.Associated), ct);
        ProjectConversationPage afterItemRepair = await store.ReadPageAsync(Tenant, ProjectId, null, 25, ct);
        afterItemRepair.Items.ShouldHaveSingleItem().ItemId.ShouldBe(AssociationId);

        // Fail when saving the enriched item after sourceKey was already persisted.
        backingStore.FailOnceKeyContains = AssociationId;
        MailboxMessageIntakeCaptured sourceEvent = IntakeEvent("graph-repaired-msg", "<repaired@contoso.test>", BaseTimeUtc.AddMinutes(1), "UTC");
        await Should.ThrowAsync<InvalidOperationException>(() =>
            handler.HandleAsync(sourceEvent, Tenant, sourceVersion: 2, CorrelationId, ct));

        // Redelivery of the exact same source event must complete enrichment of the conversation item.
        _ = await handler.HandleAsync(sourceEvent, Tenant, sourceVersion: 2, CorrelationId, ct);
        ProjectConversationItemView repaired = (await store.ReadPageAsync(Tenant, ProjectId, null, 25, ct)).Items.ShouldHaveSingleItem();
        repaired.SourceProviderMessageId.ShouldBe("graph-repaired-msg");
        repaired.SourceEmailVersion.ShouldBe(2);
    }

    [Fact]
    public async Task LegacySupersededPriorProjectEmailShouldNotInvokeContentSourceAndNonMailboxItemsShouldOmitSourceIntakeId()
    {
        InMemoryProjectConversationProjectionStore store = new();
        ProjectConversationItemView legacyPriorEmail = new(
            Tenant,
            ProjectId,
            "Project Alpha",
            AssociationId,
            IntakeId,
            ProjectConversationItemKind.EmailDerived,
            ProjectConversationActorKind.Mailbox,
            "Mailbox event",
            BaseTimeUtc,
            LifecycleState.Associated,
            AssociationThresholdBand.Auto,
            0.96,
            AssociationId,
            "controlled-mailbox-001",
            "graph-prior-msg",
            "<prior@contoso.test>",
            "conversation-001",
            "thread-001",
            BaseTimeUtc,
            null,
            null,
            "UTC",
            "Microsoft 365 mailbox",
            AssociationCandidateView.MailboxSourceProvenance,
            "metadata_only",
            "collaboration_input",
            ProjectConversationItemView.CurrentSchemaVersion,
            5,
            CorrelationId);
        ProjectConversationItemView pairedCorrectionDecision = legacyPriorEmail with
        {
            ItemId = ProjectConversationItemView.DecisionItemIdFor(AssociationId, 5),
            Kind = ProjectConversationItemKind.SystemDecision,
            ActorKind = ProjectConversationActorKind.SystemDecision,
            ActorLabel = "System decision",
            LifecycleState = LifecycleState.Corrected,
            CorrectionKind = AssociationCorrectionKind.ProjectReassignment,
            PriorProjectId = ProjectId,
            CorrectedProjectId = "project-beta",
        };
        ProjectConversationItemView nonMailboxFailure = legacyPriorEmail with
        {
            ItemId = "failure:op-001:failure:6",
            IntakeId = "op-001",
            Kind = ProjectConversationItemKind.FailureState,
            ActorKind = ProjectConversationActorKind.SystemStatus,
            ActorLabel = "System status",
            SourceProvenance = "failure-state",
            SourceVersion = 6,
            OccurredAt = BaseTimeUtc.AddMinutes(1),
        };
        await store.UpsertAsync(legacyPriorEmail, TestContext.Current.CancellationToken);
        await store.UpsertAsync(pairedCorrectionDecision, TestContext.Current.CancellationToken);
        await store.UpsertAsync(nonMailboxFailure, TestContext.Current.CancellationToken);

        RecordingContentSource contentSource = new(new MailboxMessageContentResult(true, "available", "SHOULD-NOT-BE-FETCHED")
        {
            ContentState = EmailSourceContentState.Available,
        });

        using WebApplicationFactory<Program> factory = BuildFactory(store, contentSource, authorizedProject: ProjectId);
        HttpResponseMessage response = await factory
            .CreateClient()
            .GetAsync($"/api/v1/projects/{ProjectId}/conversation", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        contentSource.CallCount.ShouldBe(0);
        string rawJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        rawJson.ShouldNotContain("SHOULD-NOT-BE-FETCHED");

        ProjectConversationResponse parsed = JsonSerializer.Deserialize<ProjectConversationResponse>(rawJson, WebJson).ShouldNotBeNull();
        ProjectConversationItem emailItem = parsed.Items.Single(static i => i.Kind == ProjectConversationItemKind.EmailDerived);
        emailItem.SourceContentState.ShouldBe(EmailSourceContentState.Stale);
        emailItem.SourceEvidenceFreshness.ShouldBe(SourceEvidenceFreshness.Stale);

        ProjectConversationItem failureItem = parsed.Items.Single(static i => i.Kind == ProjectConversationItemKind.FailureState);
        failureItem.SourceIntakeId.ShouldBeNull();
    }

    private static WebApplicationFactory<Program> BuildFactory(
        IProjectConversationProjectionStore store,
        IMailboxMessageContentSource contentSource,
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
                services.RemoveAll<IMailboxMessageContentSource>();
                services.AddSingleton(contentSource);
                services.AddFixturePrincipalAuthentication()
                    .AddSingleton<IStartupFilter>(new AuthorizedPrincipalStartupFilter(authorizedProject));
            }));

    private static MailboxMessageIntakeCaptured IntakeEvent(
        string providerMessageId,
        string internetMessageId,
        DateTimeOffset capturedAtUtc,
        string sourceTimezone)
        => new(
            IntakeId,
            providerMessageId,
            internetMessageId,
            "conversation-001",
            "thread-001",
            "controlled-mailbox-001",
            new MailboxParticipantIdentity("sender@contoso.test", "Alice Example"),
            [new MailboxRecipientIdentity("team@contoso.test", "Project Team", "to")],
            BaseTimeUtc,
            BaseTimeUtc.AddMinutes(-1),
            BaseTimeUtc.AddMinutes(-2),
            [],
            sourceTimezone,
            "m365-delta",
            AssociationCandidateView.MailboxSourceProvenance,
            "intake-kernel.v1",
            "metadata_only",
            "collaboration_input",
            1,
            CapturedAtUtc: capturedAtUtc,
            ContentProvenance: new MailboxContentProvenance(
                SubjectPresent: true,
                SubjectDigestSha256: "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                ContentPresent: true,
                ContentMediaType: "text/html",
                ContentDigestSha256: "sha256:abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789",
                ContentByteLength: 256,
                ProvenanceVersion: MailboxContentProvenance.CurrentProvenanceVersion));

    private static AssociationNotification AssociatedNotification(long sourceVersion, LifecycleState lifecycleState)
        => new(
            Tenant,
            AssociationId,
            IntakeId,
            "controlled-mailbox-001",
            "conversation-001",
            "thread-001",
            ProjectId,
            "Project Alpha",
            lifecycleState,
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

    private sealed class RecordingContentSource(MailboxMessageContentResult result) : IMailboxMessageContentSource
    {
        public int CallCount { get; private set; }

        public Task<MailboxMessageContentResult> GetAsync(
            string tenantId,
            string projectId,
            string sourceMessageId,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(result);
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

    private sealed class AuthorizedPrincipalStartupFilter(string authorizedProject) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            => app =>
            {
                app.Use(async (context, middlewareNext) =>
                {
                    Claim[] claims =
                    [
                        new("sub", "actor-story-32"),
                        new("eventstore:tenant", Tenant),
                        new(ParticipantAuthorizationStage.ProjectOwnerClaim, authorizedProject),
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
