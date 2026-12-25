using System.Text.Json;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Tests.Projections;
using Hexalith.ChatBot.Server.Tests.Gateway.Status;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Streams;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Adapters.Folders;
using Hexalith.ChatBot.Server.Adapters.Mailbox;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Lifecycle;

public sealed class AttachmentCaptureCoordinatorTests
{
    private const string Tenant = "tenant-alpha";
    private const string OtherTenant = "tenant-beta";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset DetectedAt = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CaptureShouldStoreAvailableAttachmentAndProjectFolderFileReferences()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachments().ConfigureAwait(true);
        FakeMailboxContentSource content = new(MailboxAttachmentContentResult.Available("hello"u8.ToArray(), "text/plain", "hashref_abc"));
        FakeFolderStore folders = new();
        AttachmentCaptureCoordinator coordinator = new(store, content, folders);

        AttachmentCaptureCoordinatorResult result = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        result.ShouldBe(new AttachmentCaptureCoordinatorResult(1, 1, 0));
        folders.Requests.Count.ShouldBe(1);
        ProjectConversationItemView attachment = await SingleAttachmentAsync(store).ConfigureAwait(true);
        attachment.AttachmentStorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Captured);
        attachment.AttachmentFolderId.ShouldBe("folder-project-001");
        attachment.AttachmentFileId.ShouldBe("file-graph-attachment-001-0");
        attachment.AttachmentDuplicateState.ShouldBe("unique");
        attachment.AttachmentRetryState.ShouldBe("not-retryable");
        attachment.AttachmentAiContextEligibility.ShouldBe("pending-scan");
    }

    [Fact]
    public async Task CaptureShouldDegradeUnavailableContentWithoutFolderOrFileReferences()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachments().ConfigureAwait(true);
        AttachmentCaptureCoordinator coordinator = new(
            store,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Unavailable("graph_attachment_unavailable")),
            new ContentAwareFolderStore());

        AttachmentCaptureCoordinatorResult result = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        result.ShouldBe(new AttachmentCaptureCoordinatorResult(1, 0, 1));
        ProjectConversationItemView attachment = await SingleAttachmentAsync(store).ConfigureAwait(true);
        attachment.AttachmentStorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Unavailable);
        attachment.AttachmentFolderId.ShouldBeNull();
        attachment.AttachmentFileId.ShouldBeNull();
        attachment.AttachmentRetryState.ShouldBe("not-retryable");
    }

    [Fact]
    public async Task CaptureShouldProjectFoldersUnavailableAsRetryableMetadataOnlyState()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachments().ConfigureAwait(true);
        AttachmentCaptureCoordinator coordinator = new(
            store,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("hello"u8.ToArray(), "text/plain", "hashref_abc")),
            new UnavailableFolderStore());

        await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        ProjectConversationItemView attachment = await SingleAttachmentAsync(store).ConfigureAwait(true);
        attachment.AttachmentStorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Retryable);
        attachment.AttachmentFolderId.ShouldBeNull();
        attachment.AttachmentFileId.ShouldBeNull();
        attachment.AttachmentRetryState.ShouldBe("retryable");
    }

    [Fact]
    public async Task CaptureReplayShouldSuppressDuplicateStorageAfterSuccess()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachments().ConfigureAwait(true);
        FakeFolderStore folders = new();
        AttachmentCaptureCoordinator coordinator = new(
            store,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("hello"u8.ToArray(), "text/plain", "hashref_abc")),
            folders);

        AttachmentCaptureCoordinatorResult first = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);
        AttachmentCaptureCoordinatorResult replay = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        first.EvaluatedCount.ShouldBe(1);
        replay.EvaluatedCount.ShouldBe(0);
        folders.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task CaptureShouldKeepDuplicateProviderAttachmentIdsDistinctByOrdinal()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachments(
            new MailboxAttachmentReference("graph-attachment-duplicate", "one.pdf", "application/pdf", 100),
            new MailboxAttachmentReference("graph-attachment-duplicate", "two.pdf", "application/pdf", 200)).ConfigureAwait(true);
        var review = new RecordingReviewWriter();
        AttachmentCaptureCoordinator coordinator = new(
            store,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("hello"u8.ToArray(), "application/pdf", "hashref_abc")),
            new FakeFolderStore(), reviewWriter: review);

        AttachmentCaptureCoordinatorResult result = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        result.StoredCount.ShouldBe(2);
        review.Transitions.Count(t => t.State == "recovered").ShouldBe(2);
        ProjectConversationItemView[] attachments = (await store.ReadPageAsync(Tenant, "project-001", null, 25, TestContext.Current.CancellationToken))
            .Items
            .Where(static item => item.Kind == ProjectConversationItemKind.Attachment)
            .OrderBy(static item => item.AttachmentDisplayName, StringComparer.Ordinal)
            .ToArray();
        attachments.Select(static item => item.AttachmentFileId).ShouldBe(["file-graph-attachment-duplicate-0", "file-graph-attachment-duplicate-1"], ignoreOrder: false);
    }

    [Fact]
    public async Task StorageOutcomeShouldRejectStaleReplayWithoutChangingReferences()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachments().ConfigureAwait(true);
        ProjectConversationAttachmentStorageCandidate candidate = (await store
            .GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, TestContext.Current.CancellationToken))
            .ShouldHaveSingleItem();

        await store.UpsertAttachmentStorageOutcomeAsync(
            ProjectConversationAttachmentStorageOutcomeView.Stored(candidate, "folder-current", "file-current", "unique", "not-retryable", "pending-scan", [], 10, CorrelationId),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        await store.UpsertAttachmentStorageOutcomeAsync(
            ProjectConversationAttachmentStorageOutcomeView.Failed(candidate, ProjectConversationAttachmentStatus.Retryable, "not-evaluated", "retryable", "not-eligible", 9, CorrelationId),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        await store.UpsertAttachmentStorageOutcomeAsync(
            ProjectConversationAttachmentStorageOutcomeView.Failed(candidate, ProjectConversationAttachmentStatus.Retryable, "not-evaluated", "retryable", "not-eligible", 11, CorrelationId),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        ProjectConversationItemView attachment = await SingleAttachmentAsync(store).ConfigureAwait(true);
        attachment.AttachmentStorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Captured);
        attachment.AttachmentFolderId.ShouldBe("folder-current");
        attachment.AttachmentFileId.ShouldBe("file-current");
    }

    [Fact]
    public async Task CaptureShouldNotStoreForCorrectingAssociationState()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachmentsState(lifecycleState: LifecycleState.CorrectionDelayed).ConfigureAwait(true);
        FakeFolderStore folders = new();
        AttachmentCaptureCoordinator coordinator = new(
            store,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("hello"u8.ToArray(), "text/plain", "hashref_abc")),
            folders);

        AttachmentCaptureCoordinatorResult result = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        result.EvaluatedCount.ShouldBe(0);
        folders.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task CaptureShouldNotStoreForSupersededAssociationState()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachmentsState(
            supersededByAssociationId: "01ARZ3NDEKTSV4RRFFQ69G5FC9",
            isCorrectedContextStale: true).ConfigureAwait(true);
        FakeFolderStore folders = new();
        AttachmentCaptureCoordinator coordinator = new(
            store,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("hello"u8.ToArray(), "text/plain", "hashref_abc")),
            folders);

        AttachmentCaptureCoordinatorResult result = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        result.EvaluatedCount.ShouldBe(0);
        folders.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task CaptureShouldUseTenantScopedCandidatesOnly()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachments().ConfigureAwait(true);
        await AddAssociationAndAttachmentsAsync(store, OtherTenant, "other-project", LifecycleState.Associated).ConfigureAwait(true);
        FakeFolderStore folders = new();
        AttachmentCaptureCoordinator coordinator = new(
            store,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("hello"u8.ToArray(), "text/plain", "hashref_abc")),
            folders);

        AttachmentCaptureCoordinatorResult result = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        result.StoredCount.ShouldBe(1);
        folders.Requests.ShouldHaveSingleItem().TenantId.ShouldBe(Tenant);
        (await store.ReadPageAsync(OtherTenant, "other-project", null, 25, TestContext.Current.CancellationToken))
            .Items
            .Single(static item => item.Kind == ProjectConversationItemKind.Attachment)
            .AttachmentStorageStatus
            .ShouldBe(ProjectConversationAttachmentStatus.Pending);
    }

    [Fact]
    public async Task StorageOutcomeShouldHideFolderFileReferencesForRedactedAttachmentRows()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachmentsState(redactionState: "redacted").ConfigureAwait(true);
        ProjectConversationAttachmentStorageCandidate candidate = (await store
            .GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, TestContext.Current.CancellationToken))
            .ShouldHaveSingleItem();

        await store.UpsertAttachmentStorageOutcomeAsync(
            ProjectConversationAttachmentStorageOutcomeView.Stored(candidate, "folder-hidden", "file-hidden", "unique", "not-retryable", "pending-scan", [], 10, CorrelationId),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        ProjectConversationItemView attachment = await SingleAttachmentAsync(store).ConfigureAwait(true);
        attachment.AttachmentStorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Captured);
        attachment.AttachmentFolderId.ShouldBeNull();
        attachment.AttachmentFileId.ShouldBeNull();
        attachment.AttachmentDisplayName.ShouldBeNull();
    }

    [Fact]
    public async Task CaptureShouldScanCleanAttachmentBeforeGrantingFileAndAiActions()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachments().ConfigureAwait(true);
        FakeFolderStore folders = new();
        AttachmentCaptureCoordinator coordinator = new(
            store,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("hello"u8.ToArray(), "application/pdf", "hashref_abc")),
            folders,
            new DefaultAttachmentSafetyPolicy(new FixedAttachmentScanner(AttachmentScanResult.Clean())));

        AttachmentCaptureCoordinatorResult result = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        result.ShouldBe(new AttachmentCaptureCoordinatorResult(1, 1, 0));
        folders.Requests.Count.ShouldBe(1);
        ProjectConversationItemView attachment = await SingleAttachmentAsync(store).ConfigureAwait(true);
        attachment.AttachmentStorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Captured);
        attachment.AttachmentScanStatus.ShouldBe(ProjectConversationAttachmentStatus.Captured);
        attachment.AttachmentAiContextEligibility.ShouldBe("eligible");
        attachment.AttachmentAllowedActions.ShouldBe(["add-to-ai-context", "open-governed-file"], ignoreOrder: true);
        attachment.SafeNextAction.ShouldBe("none");
    }

    [Fact]
    public async Task CaptureShouldNotStoreUnsafeAttachmentAndShouldProjectSafeMetadataOnlyState()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachments().ConfigureAwait(true);
        FakeFolderStore folders = new();
        AttachmentCaptureCoordinator coordinator = new(
            store,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("unsafe"u8.ToArray(), "application/pdf", "hashref_unsafe")),
            folders,
            new DefaultAttachmentSafetyPolicy(new FixedAttachmentScanner(AttachmentScanResult.Unsafe("raw signature family must not leak"))));

        AttachmentCaptureCoordinatorResult result = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        result.ShouldBe(new AttachmentCaptureCoordinatorResult(1, 0, 1));
        folders.Requests.ShouldBeEmpty();
        ProjectConversationItemView attachment = await SingleAttachmentAsync(store).ConfigureAwait(true);
        attachment.AttachmentStorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Pending);
        attachment.AttachmentScanStatus.ShouldBe(ProjectConversationAttachmentStatus.Unsafe);
        attachment.AttachmentFolderId.ShouldBeNull();
        attachment.AttachmentFileId.ShouldBeNull();
        attachment.AttachmentAiContextEligibility.ShouldBe("not-eligible");
        attachment.AttachmentAllowedActions.ShouldBeEmpty();
        attachment.SafeNextAction.ShouldBe("quarantine-review");
        JsonSerializer.Serialize(attachment).ShouldNotContain("signature", Case.Insensitive);
    }

    [Fact]
    public async Task CaptureShouldApplyResolvedUnsafeHandlingAndScanOnlyOnce()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachments().ConfigureAwait(true);
        CountingAttachmentScanner scanner = new(AttachmentScanResult.Unsafe("raw scanner family"));
        AttachmentCaptureCoordinator coordinator = new(
            store,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("unsafe"u8.ToArray(), "application/pdf", "hashref_unsafe")),
            new FakeFolderStore(),
            new DefaultAttachmentSafetyPolicy(scanner),
            unsafeHandlingResolver: new FixedUnsafeHandlingResolver(AttachmentUnsafeHandling.RejectMessage));

        AttachmentCaptureCoordinatorResult result = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        result.ShouldBe(new AttachmentCaptureCoordinatorResult(1, 0, 1));
        scanner.Calls.ShouldBe(1);
        ProjectConversationItemView attachment = await SingleAttachmentAsync(store).ConfigureAwait(true);
        attachment.AttachmentScanStatus.ShouldBe(ProjectConversationAttachmentStatus.Rejected);
        attachment.SafeNextAction.ShouldBe("review-source-evidence");
        attachment.AttachmentAllowedActions.ShouldBeEmpty();
    }

    [Fact]
    public async Task CaptureShouldRedactUnauthorizedAttachmentWithoutTouchingContentOrFolders()
    {
        InMemoryProjectConversationProjectionStore store = await StoreWithAssociationAndAttachmentsState(redactionState: "redacted").ConfigureAwait(true);
        CountingMailboxContentSource content = new(MailboxAttachmentContentResult.Available("secret"u8.ToArray(), "application/pdf", "hashref_secret"));
        FakeFolderStore folders = new();
        AttachmentCaptureCoordinator coordinator = new(
            store,
            content,
            folders,
            new DefaultAttachmentSafetyPolicy(new FixedAttachmentScanner(AttachmentScanResult.Clean())),
            new ProjectionAttachmentAuthorizationService());

        AttachmentCaptureCoordinatorResult result = await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);

        result.ShouldBe(new AttachmentCaptureCoordinatorResult(1, 0, 1));
        content.Calls.ShouldBe(0);
        folders.Requests.ShouldBeEmpty();
        ProjectConversationItemView attachment = await SingleAttachmentAsync(store).ConfigureAwait(true);
        attachment.AttachmentDisplayName.ShouldBeNull();
        attachment.AttachmentFolderId.ShouldBeNull();
        attachment.AttachmentFileId.ShouldBeNull();
        attachment.AttachmentScanStatus.ShouldBe(ProjectConversationAttachmentStatus.Unavailable);
        attachment.AttachmentAiContextEligibility.ShouldBe("redacted");
        attachment.AttachmentAllowedActions.ShouldBeEmpty();
    }

    [Fact]
    public async Task DuplicateProviderIdsHaveDistinctFailureSubjectsAndOnlyTheRetriedOneExhausts()
    {
        var token = TestContext.Current.CancellationToken;
        var store = await StoreWithAssociationAndAttachments(new("duplicate", "a", "application/pdf", 1), new("duplicate", "b", "application/pdf", 2));
        var review = new RecordingReviewWriter();
        var coordinator = new AttachmentCaptureCoordinator(store, new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("data"u8.ToArray(), "application/pdf")),
            new UnavailableFolderStore(), reviewWriter: review);
        await coordinator.CaptureAsync(Request(10), token);
        review.Transitions.Select(x => x.SubjectId).Distinct().Count().ShouldBe(2);
        var target = review.Transitions[0];
        await coordinator.CaptureAsync(Request(10) with { ProjectId = target.ProjectId, AssociationId = AssociationId, SubjectId = target.SubjectId, Attempt = 4 }, token);
        review.Transitions.Where(x => x.SubjectId == target.SubjectId).Select(x => x.State).ShouldBe(["failed", "retrying", "exhausted"]);
    }

    [Fact]
    public async Task AcceptedUploadRemainsReconcilableAndDoesNotResubmit()
    {
        var token = TestContext.Current.CancellationToken;
        var store = await StoreWithAssociationAndAttachments();
        var folder = new FakeFolderStore(confirmed: false);
        var review = new RecordingReviewWriter();
        var coordinator = new AttachmentCaptureCoordinator(store, new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("content"u8.ToArray(), "text/plain")),
            folder, reviewWriter: review);
        (await coordinator.CaptureAsync(Request(10), token)).StoredCount.ShouldBe(0);
        var failed = review.Transitions.ShouldHaveSingleItem();
        failed.Reason.ShouldBe("attachment_confirmation_pending");
        await store.UpsertAttachmentSafetyOutcomeAsync(new(Tenant, failed.ProjectId, AssociationId, IntakeId, "graph-attachment-001", 0,
            ProjectConversationAttachmentStatus.Captured, "pending", [], "not-retryable", "none", "scan_clean", 10, CorrelationId, "quarantine"), token);
        var scoped = Request(10) with { ProjectId = failed.ProjectId, AssociationId = AssociationId, SubjectId = failed.SubjectId, Attempt = 1 };
        (await coordinator.CaptureAsync(scoped with { SubjectId = "missing" }, token)).EvaluatedCount.ShouldBe(0);
        (await coordinator.CaptureAsync(scoped with { SourceVersion = 9 }, token)).EvaluatedCount.ShouldBe(0);
        (await coordinator.CaptureAsync(scoped, token)).ConfirmedSubjectId.ShouldBeNull();
        folder.Requests.Count.ShouldBe(1);
        review.Transitions.ShouldNotContain(t => t.State == "recovered");
    }

    /// <summary>Each paused retry advances the failure version so the next workflow can rejoin it.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task ManualAttachmentRetryPausedByCorrectionCanRejoin(int allowedChecks, bool durable)
    {
        var token = TestContext.Current.CancellationToken;
        IProjectConversationProjectionStore store = durable ? new ReadModelProjectConversationProjectionStore(new AtomicOperationStatusReadModelStore())
            : new InMemoryProjectConversationProjectionStore();
        await AddAssociationAndAttachmentsAsync(store, Tenant, "project-001", LifecycleState.Associated);
        var review = new RecordingReviewWriter();
        var content = new CountingMailboxContentSource(MailboxAttachmentContentResult.Available("data"u8.ToArray(), "application/pdf"));
        await new AttachmentCaptureCoordinator(store, content, new UnavailableFolderStore(), reviewWriter: review)
            .CaptureAsync(Request(10), token);
        var failure = review.Transitions.ShouldHaveSingleItem();
        var retry = Request(10) with { ProjectId = failure.ProjectId, AssociationId = AssociationId, SubjectId = failure.SubjectId, Attempt = 1 };
        var folders = new FakeFolderStore { NeedsSubmissionFence = true };
        var coordinator = new AttachmentCaptureCoordinator(store, content, folders,
            reviewWriter: review, correctedContextReadiness: new SequencedCorrectionReadiness(allowedChecks));
        (await coordinator.CaptureAsync(retry, token)).DegradedCount.ShouldBe(1);
        folders.Requests.ShouldBeEmpty();
        if (allowedChecks == 0) { review.Transitions.ShouldNotContain(item => item.State == "retrying"); }
        if (allowedChecks <= 1) { content.Calls.ShouldBe(1); }
        var paused = review.Transitions.Last();
        paused.State.ShouldBe("failed");
        paused.Attempt.ShouldBe(retry.Attempt);
        paused.Generation.ShouldBe(failure.Generation);
        paused.Target.ShouldBe(failure.Target);
        (await store.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldHaveSingleItem().RetryState.ShouldBe("retryable");

        var resumed = new AttachmentCaptureCoordinator(store, content, folders, reviewWriter: review);
        (await resumed.CaptureAsync(retry with { Attempt = paused.Attempt + 1 }, token)).ConfirmedSubjectId.ShouldBe(failure.SubjectId);
        review.Transitions.Last().State.ShouldBe("recovered");
        folders.Requests.ShouldHaveSingleItem();
    }

    /// <summary>Paused initial capture publishes a recoverable failure and owner redelivery recovers it once.</summary>
    [Fact]
    public async Task PausedInitialAttachmentCaptureRecoversOnOwnerRedeliveryOnly()
    {
        var token = TestContext.Current.CancellationToken;
        var store = await StoreWithAssociationAndAttachments();
        var review = new RecordingReviewWriter();
        var content = new CountingMailboxContentSource(MailboxAttachmentContentResult.Available("data"u8.ToArray(), "application/pdf"));
        var folders = new FakeFolderStore();
        var associations = new InMemoryAssociationProjectionStore();
        AssociationProjectionHandler Handler(int allowedChecks) => new(associations, new SystemClock(), store,
            new AttachmentCaptureCoordinator(store, content, folders, reviewWriter: review,
                correctedContextReadiness: new SequencedCorrectionReadiness(allowedChecks)));
        var intake = CapturedIntake();
        await Handler(0).HandleAsync(intake, Tenant, 10, CorrelationId, token);
        var failed = review.Transitions.ShouldHaveSingleItem();
        failed.State.ShouldBe("failed");
        failed.Attempt.ShouldBe(0);
        failed.Generation.ShouldBe(10);
        (await store.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldHaveSingleItem()
            .StorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Pending);

        var ready = Handler(int.MaxValue);
        await ready.HandleAsync(intake, Tenant, 10, CorrelationId, runSideEffects: false, token);
        content.Calls.ShouldBe(0);
        await ready.HandleAsync(intake, Tenant, 10, CorrelationId, token);
        await ready.HandleAsync(intake, Tenant, 10, CorrelationId, token);
        review.Transitions.Select(item => item.State).ShouldBe(["failed", "recovered"]);
        review.Transitions.Last().Target.ShouldBe(failed.Target);
        folders.Requests.ShouldHaveSingleItem();
        (await SingleAttachmentAsync(store)).AttachmentStorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Captured);
    }

    /// <summary>Readiness loss after the initial fence leaves an unsubmitted attachment available to the corrected project.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task UnsubmittedInitialCaptureCanMoveToCorrectedProject(bool durable, bool checkConfirmation)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new AtomicOperationStatusReadModelStore();
        IProjectConversationProjectionStore store = durable ? new ReadModelProjectConversationProjectionStore(bytes)
            : new InMemoryProjectConversationProjectionStore();
        await AddAssociationAndAttachmentsAsync(store, Tenant, "project-001", LifecycleState.Associated);
        var content = new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("data"u8.ToArray(), "application/pdf"));
        var folders = new FakeFolderStore { NeedsSubmissionFence = true };
        async Task ObserveFenceAsync()
        {
            var observer = new AttachmentCaptureCoordinator(store, content, folders);
            (await observer.CaptureAsync(Request(10), token).ConfigureAwait(true)).DegradedCount.ShouldBe(1);
        }
        var paused = new AttachmentCaptureCoordinator(store, content, folders,
            correctedContextReadiness: new SequencedCorrectionReadiness(2, checkConfirmation ? ObserveFenceAsync : null));
        (await paused.CaptureAsync(Request(10), token)).DegradedCount.ShouldBe(1);
        folders.Requests.ShouldBeEmpty();

        if (durable) { store = new ReadModelProjectConversationProjectionStore(bytes); }
        var pending = (await store.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldHaveSingleItem();
        pending.StorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Pending);
        var restored = (await store.ReadPageAsync(Tenant, "project-001", null, 25, token)).Items
            .Single(item => item.Kind == ProjectConversationItemKind.Attachment);
        restored.SourceVersion.ShouldBe(10);
        restored.AttachmentStorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Pending);
        restored.AttachmentRetryState.ShouldBe("not-retryable");
        var stale = ProjectConversationAttachmentStorageOutcomeView.Failed(pending, ProjectConversationAttachmentStatus.Retryable,
            "not-evaluated", "awaiting-confirmation", "not-eligible", 9, CorrelationId);
        (await store.UpsertAttachmentStorageOutcomeAsync(stale, token)).ShouldBeFalse();
        await ReassignToSecondProjectAsync(store, token);
        await store.UpsertAttachmentReferencesAsync(ProjectConversationAttachmentSetView.FromIntake(Tenant, CapturedIntake(), 8, CorrelationId), token);
        var candidate = (await store.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldHaveSingleItem();
        candidate.ProjectId.ShouldBe("project-002");
        candidate.StorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Pending);
        candidate.RetryState.ShouldBe("not-retryable");
        var resumed = new AttachmentCaptureCoordinator(store, content, folders);
        (await resumed.CaptureAsync(Request(11), token)).StoredCount.ShouldBe(1);
        (await resumed.CaptureAsync(Request(11), token)).EvaluatedCount.ShouldBe(0);
        folders.Requests.ShouldHaveSingleItem().ProjectId.ShouldBe("project-002");
        (await store.ReadPageAsync(Tenant, "project-002", null, 25, token)).Items
            .Single(item => item.Kind == ProjectConversationItemKind.Attachment).AttachmentFolderId.ShouldBe("folder-project-002");
    }

    /// <summary>A stale capture must not roll back a real upload sharing its source version and correlation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PausedCapturePreservesCompetingUnconfirmedSubmission(bool durable)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new AtomicOperationStatusReadModelStore();
        IProjectConversationProjectionStore store = durable ? new ReadModelProjectConversationProjectionStore(bytes)
            : new InMemoryProjectConversationProjectionStore();
        await AddAssociationAndAttachmentsAsync(store, Tenant, "project-001", LifecycleState.Associated);
        var content = MailboxAttachmentContentResult.Available("data"u8.ToArray(), "application/pdf");
        var folders = new FakeFolderStore(confirmed: false) { NeedsSubmissionFence = true };
        var competing = new AttachmentCaptureCoordinator(store, new FakeMailboxContentSource(content), folders);
        var paused = new AttachmentCaptureCoordinator(store,
            new FakeMailboxContentSource(content, () => competing.CaptureAsync(Request(10), token)), folders,
            correctedContextReadiness: new SequencedCorrectionReadiness(2));
        await paused.CaptureAsync(Request(10), token);
        folders.Requests.ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");

        if (durable) { store = new ReadModelProjectConversationProjectionStore(bytes); }
        (await store.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldHaveSingleItem()
            .RetryState.ShouldBe("awaiting-confirmation");
        (await store.ReadPageAsync(Tenant, "project-001", null, 25, token)).Items
            .Single(item => item.Kind == ProjectConversationItemKind.Attachment).AttachmentRetryState.ShouldBe("awaiting-confirmation");
        await ReassignToSecondProjectAsync(store, token);
        (await store.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldBeEmpty();
    }

    /// <summary>A conditional write retry must evaluate intake replay against the newly submitted attachment.</summary>
    [Fact]
    public async Task IntakeReplayCannotEraseConcurrentSubmissionFence()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new AtomicOperationStatusReadModelStore();
        var writer = new ReadModelProjectConversationProjectionStore(bytes);
        await AddAssociationAndAttachmentsAsync(writer, Tenant, "project-001", LifecycleState.Associated);
        var owner = (await writer.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldHaveSingleItem();
        var submitted = ProjectConversationAttachmentStorageOutcomeView.Failed(owner, ProjectConversationAttachmentStatus.Retryable,
            "not-evaluated", "awaiting-confirmation", "not-eligible", 10, CorrelationId);
        var replay = new ReadModelProjectConversationProjectionStore(new InterleavedAttachmentReplayStore(bytes,
            () => writer.UpsertAttachmentStorageOutcomeAsync(submitted, token)));

        await replay.UpsertAttachmentReferencesAsync(ProjectConversationAttachmentSetView.FromIntake(Tenant, CapturedIntake(), 8, CorrelationId), token);

        bytes.ConditionalConflicts.ShouldBeGreaterThan(0);
        var reopened = new ReadModelProjectConversationProjectionStore(bytes);
        (await reopened.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldHaveSingleItem()
            .RetryState.ShouldBe("awaiting-confirmation");
        (await reopened.ReadPageAsync(Tenant, owner.ProjectId, null, 25, token)).Items
            .Single(item => item.Kind == ProjectConversationItemKind.Attachment).AttachmentRetryState.ShouldBe("awaiting-confirmation");
        await ReassignToSecondProjectAsync(reopened, token);
        (await reopened.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldBeEmpty();
    }

    /// <summary>Only completed reassignment releases the destination email while keeping the prior project's file excluded.</summary>
    [Theory]
    [InlineData(false, LifecycleState.Corrected, "complete", "complete")]
    [InlineData(true, LifecycleState.Corrected, "complete", "complete")]
    [InlineData(false, LifecycleState.Corrected, "complete", null)]
    [InlineData(true, LifecycleState.Corrected, null, "complete")]
    [InlineData(false, LifecycleState.Correcting, "correcting", "correcting")]
    [InlineData(true, LifecycleState.CorrectionDelayed, "delayed", "delayed")]
    public async Task ReassignmentReleasesEmailEvidenceOnlyAfterCompletion(bool durable, LifecycleState state,
        string? propagation, string? downstream)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new AtomicOperationStatusReadModelStore();
        IProjectConversationProjectionStore store = durable ? new ReadModelProjectConversationProjectionStore(bytes)
            : new InMemoryProjectConversationProjectionStore();
        await AddAssociationAndAttachmentsAsync(store, Tenant, "project-001", LifecycleState.Associated);
        var capture = new AttachmentCaptureCoordinator(store,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("data"u8.ToArray(), "application/pdf")),
            new FakeFolderStore { NeedsSubmissionFence = true },
            new DefaultAttachmentSafetyPolicy(new FixedAttachmentScanner(AttachmentScanResult.Clean())));
        (await capture.CaptureAsync(Request(10), token)).StoredCount.ShouldBe(1);
        var stored = (await store.ReadPageAsync(Tenant, "project-001", null, 25, token)).Items
            .Single(item => item.Kind == ProjectConversationItemKind.Attachment);
        stored.AttachmentFolderId.ShouldBe("folder-project-001");
        stored.AttachmentAllowedActions.ShouldNotBeNull().ShouldContain("add-to-ai-context");

        var destination = Workflows.AssociationCorrectionContainmentTests.ActiveCorrectionView(state) with
        {
            SourceMailboxId = "controlled-mailbox-001",
            SourceConversationId = "conversation-001",
            SourceVersion = 11,
            CorrectionKind = AssociationCorrectionKind.ProjectReassignment,
            PropagationStatus = propagation,
            DownstreamImpactStatus = downstream,
            IsCorrectedContextStale = state != LifecycleState.Corrected,
            SafeNextAction = "none",
        };
        var prior = destination with { ProjectId = "project-001", ProjectDisplayName = null, CorrectedProjectId = null };
        foreach (var view in new[] { destination, prior })
        {
            await store.UpsertAsync(ProjectConversationItemView.FromAssociationSourceContext(view).ShouldNotBeNull(), token);
            await store.UpsertAsync(ProjectConversationItemView.FromAssociationDecision(view).ShouldNotBeNull(), token);
        }

        if (durable) { store = new ReadModelProjectConversationProjectionStore(bytes); }
        var assembler = new DefaultProjectAiContextPackageAssembler();
        foreach (string project in new[] { "project-001", "project-002" })
        {
            var items = await store.ReadAiContextPackageItemsAsync(Tenant, project, token);
            var package = await assembler.AssembleAsync(new(Tenant, project, items, CorrelationId), token);
            var page = await store.ReadPageAsync(Tenant, project, null, 25, token);
            var response = ChatBotReadQueryResultMapper.BuildProjectConversationResponse(project, Tenant, page, null, CorrelationId, package);
            var attachment = response.Items.Single(item => item.Kind == ProjectConversationItemKind.Attachment);
            attachment.AttachmentFolderId.ShouldBeNull();
            attachment.AttachmentFileId.ShouldBeNull();
            attachment.AttachmentAllowedActions.ShouldBeEmpty();
            package.IncludedFiles.ShouldBeEmpty();
            package.ExcludedFiles.ShouldHaveSingleItem().SourceEvidenceReference.ShouldBeNull();
            if (project == "project-002")
            {
                attachment.AttachmentStorageStatus.ShouldBeNull();
                attachment.AttachmentScanStatus.ShouldBeNull();
                attachment.AttachmentRetryState.ShouldBeNull();
                attachment.AttachmentDuplicateState.ShouldBeNull();
            }

            if (project == "project-002" && state == LifecycleState.Corrected && propagation == "complete" && downstream == "complete")
            {
                response.ShouldSatisfyAllConditions(
                    item => item.Status.ShouldBe(ProjectConversationReadStatus.Current),
                    item => item.AiContextPackage!.SourceEvidenceReferences.ShouldBe(["conversation-001", "thread-001"]));
            }
            else
            {
                response.Status.ShouldNotBe(ProjectConversationReadStatus.Current);
                package.SourceEvidenceReferences.ShouldBeEmpty();
            }
        }
    }

    /// <summary>Only the submitted project and association own the upload fence and captured references.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReassignmentCannotRetargetAttachmentOrExposeStoredEvidence(bool durable, bool confirmed)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new AtomicOperationStatusReadModelStore();
        IProjectConversationProjectionStore store = durable ? new ReadModelProjectConversationProjectionStore(bytes)
            : new InMemoryProjectConversationProjectionStore();
        await AddAssociationAndAttachmentsAsync(store, Tenant, "project-001", LifecycleState.Associated);
        var owner = (await store.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldHaveSingleItem();
        var submitted = ProjectConversationAttachmentStorageOutcomeView.Failed(owner, ProjectConversationAttachmentStatus.Retryable,
            "not-evaluated", "awaiting-confirmation", "not-eligible", 10, CorrelationId);
        await store.UpsertAttachmentStorageOutcomeAsync(submitted, token);
        if (confirmed)
        {
            await store.UpsertAttachmentStorageOutcomeAsync(ProjectConversationAttachmentStorageOutcomeView.Stored(owner,
                "folder-a", "file-a", "unique", "none", "eligible", ["add-to-ai-context"], 10, CorrelationId), token);
        }
        if (durable) { store = new ReadModelProjectConversationProjectionStore(bytes); }
        var submittedRow = (await store.ReadPageAsync(Tenant, owner.ProjectId, null, 25, token)).Items
            .Single(item => item.Kind == ProjectConversationItemKind.Attachment);
        if (confirmed) { submittedRow.AttachmentFileId.ShouldBe("file-a"); }
        else { submittedRow.AttachmentRetryState.ShouldBe("awaiting-confirmation"); }
        var original = await ReassignToSecondProjectAsync(store, token);
        await store.UpsertAsync(original with { ItemId = "other", AssociationId = "other", SourceVersion = 11 }, token);
        (await store.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldBeEmpty();
        var destination = (await store.ReadPageAsync(Tenant, "project-002", null, 25, token)).Items
            .Single(item => item.Kind == ProjectConversationItemKind.Attachment);
        destination.AttachmentFileId.ShouldBeNull();
        destination.AttachmentFolderId.ShouldBeNull();
        destination.AttachmentAllowedActions.ShouldBeEmpty();
        destination.AttachmentStorageStatus.ShouldBeNull();
        destination.AttachmentScanStatus.ShouldBeNull();
        destination.AttachmentRetryState.ShouldBeNull();
        destination.AttachmentAiContextEligibility.ShouldBe("corrected-context-stale");
        destination.IsCorrectedContextStale.ShouldBe(true);
        var other = (await store.ReadPageAsync(Tenant, owner.ProjectId, null, 25, token)).Items
            .Single(item => item.Kind == ProjectConversationItemKind.Attachment && item.AssociationId == "other");
        other.AttachmentFileId.ShouldBeNull();
        other.AttachmentAllowedActions.ShouldBeEmpty();
    }

    [Fact]
    public async Task PermanentFolderFailureRetainsOwnerClassification()
    {
        var review = new RecordingReviewWriter();
        var coordinator = new AttachmentCaptureCoordinator(await StoreWithAssociationAndAttachments(),
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Unavailable("source_unavailable")), new ContentAwareFolderStore(), reviewWriter: review);
        await coordinator.CaptureAsync(Request(10), TestContext.Current.CancellationToken);
        review.Transitions.ShouldHaveSingleItem().State.ShouldBe("nonretryable");
    }

    [Fact]
    public async Task AcceptedTransitionReceiptWithoutCommitCannotMarkCaptured()
    {
        var token = TestContext.Current.CancellationToken;
        var store = await StoreWithAssociationAndAttachments();
        var gateway = new UncommittedGateway();
        using var services = new ServiceCollection().AddSingleton<IAuthoritativeEventStreamReader>(new ReviewQueueTestStreamReader(_ => null)).BuildServiceProvider();
        var writer = new WorkflowReviewCommandWriter(gateway, new DataProtectionChatBotAdmissionMarker(new EphemeralDataProtectionProvider()),
            services.GetRequiredService<IServiceScopeFactory>());
        var coordinator = new AttachmentCaptureCoordinator(store, new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("data"u8.ToArray(), "text/plain")),
            new FakeFolderStore(), reviewWriter: writer);
        (await Should.ThrowAsync<InvalidOperationException>(() => coordinator.CaptureAsync(Request(10), token))).Message.ShouldBe("workflow_review_commit_unconfirmed");
        gateway.Submitted.ShouldBe(1);
        (await SingleAttachmentAsync(store)).AttachmentStorageStatus.ShouldBe(ProjectConversationAttachmentStatus.Pending);
    }

    /// <summary>Contending on a submission fence during a manual retry must record failure instead of stranding the review stream in retrying.</summary>
    [Fact]
    public async Task ManualAttachmentRetryWithContendedSubmissionFenceRecordsFailedInsteadOfStrandingRetrying()
    {
        var token = TestContext.Current.CancellationToken;
        var readModel = new AtomicOperationStatusReadModelStore();
        var backingStore = new ReadModelProjectConversationProjectionStore(readModel);
        await AddAssociationAndAttachmentsAsync(
            backingStore,
            Tenant,
            "project-001",
            LifecycleState.Associated,
            "metadata_only",
            [new MailboxAttachmentReference("graph-attachment-001", "invoice.pdf", "application/pdf", 4096)]);
        var candidate = (await backingStore.GetAttachmentStorageCandidatesAsync(Tenant, IntakeId, token)).ShouldHaveSingleItem();
        string subjectId = ProjectConversationStableId.Hash(JsonSerializer.Serialize(
            new[] { candidate.AssociationId, candidate.IntakeId, candidate.ProviderAttachmentId, candidate.Ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture) }));

        // Interleave a competing submission fence right before the manual retry tries its conditional fence save.
        var competingFence = ProjectConversationAttachmentStorageOutcomeView.Failed(
            candidate, ProjectConversationAttachmentStatus.Retryable, "not-evaluated", "awaiting-confirmation", "not-eligible",
            candidate.SourceVersion, CorrelationId) with
        {
            SubmissionFenceId = "competing-fence-001",
            BeforeSubmission = candidate.Snapshot,
        };
        var contendedStore = new ReadModelProjectConversationProjectionStore(
            new InterleavedAttachmentReplayStore(readModel, async () =>
                (await backingStore.UpsertAttachmentStorageOutcomeAsync(competingFence, token).ConfigureAwait(false)).ShouldBeTrue()));

        var reviewWriter = new RecordingReviewWriter();
        var folderStore = new FakeFolderStore { NeedsSubmissionFence = true };
        var coordinator = new AttachmentCaptureCoordinator(
            contendedStore,
            new FakeMailboxContentSource(MailboxAttachmentContentResult.Available("data"u8.ToArray(), "application/pdf")),
            folderStore,
            reviewWriter: reviewWriter);

        var result = await coordinator.CaptureAsync(
            new AttachmentCaptureCoordinatorRequest(Tenant, IntakeId, candidate.SourceVersion, CorrelationId,
                candidate.ProjectId, candidate.AssociationId, subjectId, Attempt: 1, RetryId: "retry-001"),
            token);

        result.EvaluatedCount.ShouldBe(1);
        result.StoredCount.ShouldBe(0);
        result.DegradedCount.ShouldBe(1);
        reviewWriter.Transitions.Select(static t => (t.State, t.Reason)).ShouldBe(
        [
            ("retrying", "retry_started"),
            ("failed", "attachment_capture_in_progress"),
        ]);
    }

    private sealed class UncommittedGateway : IEventStoreGatewayClient
    {
        public int Submitted { get; private set; }
        public Task<SubmitCommandResponse> SubmitCommandAsync(SubmitCommandRequest request, CancellationToken cancellationToken = default)
        {
            Submitted++;
            return Task.FromResult(new SubmitCommandResponse(request.CorrelationId!, MessageId: request.MessageId));
        }
        public Task<EventStoreQueryResult> SubmitQueryAsync(SubmitQueryRequest request, string? ifNoneMatch = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EventStoreQueryResult<T>> SubmitQueryAsync<T>(SubmitQueryRequest request, string? ifNoneMatch = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<StreamReadPage> ReadStreamAsync(StreamReadRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class RecordingReviewWriter : Server.Lifecycle.Workflows.IWorkflowReviewCommandWriter
    {
        public List<Server.Operations.RecordWorkflowReviewTransition> Transitions { get; } = [];
        public Task RecordAsync(string tenant, string correlation, Server.Operations.RecordWorkflowReviewTransition command, CancellationToken token)
        {
            Transitions.Add(command);
            return Task.CompletedTask;
        }
    }

    private static AttachmentCaptureCoordinatorRequest Request(long sourceVersion)
        => new(Tenant, IntakeId, sourceVersion, CorrelationId);

    private static async Task<ProjectConversationItemView> ReassignToSecondProjectAsync(IProjectConversationProjectionStore store, CancellationToken token)
    {
        var original = (await store.ReadPageAsync(Tenant, "project-001", null, 25, token).ConfigureAwait(true)).Items
            .Single(item => item.Kind == ProjectConversationItemKind.EmailDerived);
        var prior = original with { SourceVersion = 11, LifecycleState = LifecycleState.Corrected, PriorProjectId = original.ProjectId };
        await store.UpsertAsync(prior, token).ConfigureAwait(true);
        await store.UpsertAsync(prior with { ProjectId = "project-002", CorrectedProjectId = "project-002" }, token).ConfigureAwait(true);
        return original;
    }

    private static async Task<InMemoryProjectConversationProjectionStore> StoreWithAssociationAndAttachments(
        params MailboxAttachmentReference[] attachments)
    {
        InMemoryProjectConversationProjectionStore store = new();
        await AddAssociationAndAttachmentsAsync(
            store,
            Tenant,
            "project-001",
            LifecycleState.Associated,
            "metadata_only",
            attachments.Length == 0
                ? [new MailboxAttachmentReference("graph-attachment-001", "invoice.pdf", "application/pdf", 4096)]
                : attachments).ConfigureAwait(true);
        return store;
    }

    private static async Task<InMemoryProjectConversationProjectionStore> StoreWithAssociationAndAttachmentsState(
        LifecycleState lifecycleState = LifecycleState.Associated,
        string redactionState = "metadata_only",
        string? supersededByAssociationId = null,
        bool isCorrectedContextStale = false)
    {
        InMemoryProjectConversationProjectionStore store = new();
        await AddAssociationAndAttachmentsAsync(
            store,
            Tenant,
            "project-001",
            lifecycleState,
            redactionState,
            supersededByAssociationId: supersededByAssociationId,
            isCorrectedContextStale: isCorrectedContextStale).ConfigureAwait(true);
        return store;
    }

    private static async Task AddAssociationAndAttachmentsAsync(
        IProjectConversationProjectionStore store,
        string tenantId,
        string projectId,
        LifecycleState lifecycleState,
        string redactionState = "metadata_only",
        IReadOnlyList<MailboxAttachmentReference>? attachments = null,
        string? supersededByAssociationId = null,
        bool isCorrectedContextStale = false)
    {
        await store.UpsertAttachmentReferencesAsync(
            ProjectConversationAttachmentSetView.FromIntake(
                tenantId,
                CapturedIntake(attachments, redactionState),
                8,
                CorrelationId),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        await store.UpsertAsync(
            new ProjectConversationItemView(
                tenantId,
                projectId,
                "Project One",
                AssociationId,
                IntakeId,
                ProjectConversationItemKind.EmailDerived,
                ProjectConversationActorKind.Mailbox,
                "Mailbox event",
                DetectedAt,
                lifecycleState,
                AssociationThresholdBand.Auto,
                0.9,
                AssociationId,
                "controlled-mailbox-001",
                "graph-message-001",
                "<internet-message-001@example.test>",
                "conversation-001",
                "thread-001",
                DetectedAt,
                DetectedAt.AddMinutes(-2),
                DetectedAt.AddMinutes(-3),
                "UTC",
                "Microsoft 365 mailbox",
                "m365-mailbox-intake",
                redactionState,
                "collaboration_input",
                ProjectConversationItemView.CurrentSchemaVersion,
                9,
                CorrelationId,
                SupersededByAssociationId: supersededByAssociationId,
                IsCorrectedContextStale: isCorrectedContextStale),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
    }

    private static MailboxMessageIntakeCaptured CapturedIntake(IReadOnlyList<MailboxAttachmentReference>? attachments = null,
        string redactionState = "metadata_only")
        => new(IntakeId, "graph-message-001", "<internet-message-001@example.test>", "conversation-001", "thread-001",
            "controlled-mailbox-001", new MailboxParticipantIdentity("sender-safe-label", "redacted"), [],
            DetectedAt, DetectedAt.AddMinutes(-2), DetectedAt.AddMinutes(-3),
            attachments ?? [new MailboxAttachmentReference("graph-attachment-001", "invoice.pdf", "application/pdf", 4096)],
            "UTC", "opaque-source-context", "m365-mailbox-intake", "association-deterministic.kernel.m0.v1",
            redactionState, "collaboration_input", 1);

    private static async Task<ProjectConversationItemView> SingleAttachmentAsync(InMemoryProjectConversationProjectionStore store)
        => (await store.ReadPageAsync(Tenant, "project-001", null, 25, TestContext.Current.CancellationToken).ConfigureAwait(true))
            .Items
            .Single(static item => item.Kind == ProjectConversationItemKind.Attachment);

    private sealed class FakeMailboxContentSource(MailboxAttachmentContentResult result, Func<Task>? onFetch = null) : IMailboxAttachmentContentSource
    {
        public async ValueTask<MailboxAttachmentContentResult> FetchAttachmentContentAsync(
            MailboxAttachmentContentRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (onFetch is not null) { await onFetch().ConfigureAwait(true); }
            return result;
        }
    }

    private sealed class CountingMailboxContentSource(MailboxAttachmentContentResult result) : IMailboxAttachmentContentSource
    {
        public int Calls { get; private set; }

        public ValueTask<MailboxAttachmentContentResult> FetchAttachmentContentAsync(
            MailboxAttachmentContentRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return ValueTask.FromResult(result);
        }
    }

    private sealed class FakeFolderStore(bool confirmed = true) : IFolderStore
    {
        public bool NeedsSubmissionFence { get; init; }

        public List<StoreMailboxAttachmentRequest> Requests { get; } = [];

        public ValueTask<MailboxAttachmentStorageResult> StoreMailboxAttachmentAsync(
            StoreMailboxAttachmentRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request);
            return ValueTask.FromResult(MailboxAttachmentStorageResult.Succeeded(new StoredMailboxAttachmentReference(
                $"folder-{request.ProjectId}",
                $"file-{request.ProviderAttachmentId}-{request.Ordinal}",
                "unique",
                "not-retryable",
                "pending-scan",
                [],
                $"operation-{request.ProviderAttachmentId}-{request.Ordinal}",
                $"idempotency-{request.ProviderAttachmentId}-{request.Ordinal}", ContentConfirmed: confirmed)));
        }
    }

    private sealed class ContentAwareFolderStore : IFolderStore
    {
        public ValueTask<MailboxAttachmentStorageResult> StoreMailboxAttachmentAsync(
            StoreMailboxAttachmentRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(MailboxAttachmentStorageResult.Failed(new AttachmentStorageFailure(
                ProjectConversationAttachmentStatus.Unavailable,
                "not-evaluated",
                "not-retryable",
                "not-eligible",
                request.Content.ReasonCode)));
        }
    }

    private sealed class FixedAttachmentScanner(AttachmentScanResult result) : IAttachmentScanner
    {
        public ValueTask<AttachmentScanResult> ScanAsync(AttachmentScanRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class CountingAttachmentScanner(AttachmentScanResult result) : IAttachmentScanner
    {
        public int Calls { get; private set; }

        public ValueTask<AttachmentScanResult> ScanAsync(AttachmentScanRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return ValueTask.FromResult(result);
        }
    }

    private sealed class FixedUnsafeHandlingResolver(string unsafeHandling) : IAttachmentUnsafeHandlingResolver
    {
        public ValueTask<string> ResolveUnsafeHandlingAsync(
            AttachmentUnsafeHandlingResolutionRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(unsafeHandling);
        }
    }
}
