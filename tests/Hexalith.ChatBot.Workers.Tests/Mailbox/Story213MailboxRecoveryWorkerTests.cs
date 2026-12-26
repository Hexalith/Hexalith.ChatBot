using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Recovery;
using Hexalith.ChatBot.Workers.Mailbox;

using Shouldly;

using ContractChatBotSurfaceOrigin = Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin;
using ContractMailboxAuthenticityStrictness = Hexalith.ChatBot.Contracts.Enums.MailboxAuthenticityStrictness;
using ContractMailboxIntakeOutcomeState = Hexalith.ChatBot.Contracts.Enums.MailboxIntakeOutcomeState;
using ContractMailboxSourceActivationState = Hexalith.ChatBot.Contracts.Enums.MailboxSourceActivationState;
using ContractMailboxSourceControlState = Hexalith.ChatBot.Contracts.Enums.MailboxSourceControlState;
using ContractRecoveryFailureClassificationState = Hexalith.ChatBot.Contracts.Enums.RecoveryFailureClassificationState;
using ContractRetryMailboxIntake = Hexalith.ChatBot.Contracts.Commands.RetryMailboxIntake;
using GeneratedLifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState;

namespace Hexalith.ChatBot.Workers.Tests.Mailbox;

/// <summary>
/// Story 2.13 AC2, AC4, AC6 verification for <see cref="GraphMailboxIntakeWorker.ProcessWithRecoveryAsync"/>
/// and <see cref="GraphMailboxIntakeWorker.SubmitRetryAsync"/>.
/// </summary>
public sealed class Story213MailboxRecoveryWorkerTests
{
    private const string TenantAlpha = "tenant-alpha";
    private const string TenantBeta = "tenant-beta";
    private const string MailboxAlpha = "controlled-mailbox-alpha";
    private const string MailboxBeta = "controlled-mailbox-beta";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string ExistingSourceIntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";

    [Theory]
    [InlineData("permission-revoked", ChatBotMessageCodes.GraphPermissionRevoked, ContractRecoveryFailureClassificationState.Terminal, false, "tenant-admin")]
    [InlineData("token-expired", ChatBotMessageCodes.GraphTokenExpired, ContractRecoveryFailureClassificationState.Retryable, false, "mailbox-admin")]
    [InlineData("throttled", ChatBotMessageCodes.GraphThrottled, ContractRecoveryFailureClassificationState.Retryable, false, "operations-admin")]
    [InlineData("partial-access", ChatBotMessageCodes.GraphPartialAccess, ContractRecoveryFailureClassificationState.Retryable, false, "operations-admin")]
    [InlineData("delayed-delivery", ChatBotMessageCodes.GraphDelayedDelivery, ContractRecoveryFailureClassificationState.Retryable, false, "operations-admin")]
    [InlineData("subscription-expired", ChatBotMessageCodes.GraphSubscriptionExpired, ContractRecoveryFailureClassificationState.Retryable, false, "mailbox-admin")]
    [InlineData("permission-drift", ChatBotMessageCodes.GraphPermissionDrift, ContractRecoveryFailureClassificationState.Terminal, false, "tenant-admin")]
    [InlineData("dependency-outage", ChatBotMessageCodes.DependencyDegraded, ContractRecoveryFailureClassificationState.Retryable, false, "operations-admin")]
    [InlineData("lease-expired", ChatBotMessageCodes.WorkflowLeaseExpired, ContractRecoveryFailureClassificationState.Retryable, false, "operations-admin")]
    [InlineData("poison-work", ChatBotMessageCodes.WorkflowPoisonQuarantined, ContractRecoveryFailureClassificationState.Quarantined, true, "operations-admin")]
    public async Task ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerConditionsWithoutDuplicateSubmissions(
        string scenario,
        string expectedReason,
        ContractRecoveryFailureClassificationState expectedState,
        bool expectedDeadLetter,
        string expectedOwnerRole)
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        RecordingClient client = new();
        InMemoryMailboxIntakeDeadLetterStore deadLetters = new();
        InMemoryMailboxIntakeAttemptTracker tracker = new();
        GraphMailboxFetchResult fetchResult = scenario switch
        {
            "permission-revoked" => GraphMailboxFetchResult.PermissionRevoked(),
            "token-expired" => GraphMailboxFetchResult.TokenExpired(),
            "throttled" => GraphMailboxFetchResult.Throttled(TimeSpan.FromSeconds(45)),
            "partial-access" => GraphMailboxFetchResult.PartialAccess(),
            "delayed-delivery" => GraphMailboxFetchResult.DelayedDelivery(),
            "subscription-expired" => GraphMailboxFetchResult.SubscriptionExpired(),
            "permission-drift" => GraphMailboxFetchResult.PermissionDrift(),
            "dependency-outage" => GraphMailboxFetchResult.DependencyOutage(),
            "lease-expired" => GraphMailboxFetchResult.LeaseExpired(),
            "poison-work" => GraphMailboxFetchResult.PoisonWork(),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        GraphMailboxIntakeWorker worker = CreateWorker(
            TenantAlpha,
            Pattern(MailboxAlpha),
            new StubGraphSource(_ => Task.FromResult(fetchResult)),
            client,
            clock,
            deadLetters,
            tracker);

        MailboxIntakeWorkerResult result = await worker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, $"msg-{scenario}", null),
            CorrelationId,
            ExistingSourceIntakeId,
            cancellationToken: TestContext.Current.CancellationToken);

        result.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Recoverable);
        result.ReasonCode.ShouldBe(expectedReason);
        result.RecoveryClassification.ShouldNotBeNull();
        result.RecoveryClassification!.State.ShouldBe(expectedState);
        result.RecoveryClassification.RetryProfileVersion.ShouldBe(RetryProfileCatalog.VersionV1);
        result.RecoveryClassification.OwnerRole.ShouldBe(expectedOwnerRole);
        result.RecoveryClassification.CorrelationId.ShouldBe(CorrelationId);
        result.RecoveryClassification.OperationId.ShouldBe(ExistingSourceIntakeId);
        result.DeadLettered.ShouldBe(expectedDeadLetter);
        client.Submissions.ShouldBeEmpty();

        if (scenario == "throttled")
        {
            result.RecoveryClassification.NextRetryAtUtc.ShouldBe(clock.UtcNow.AddSeconds(45));
        }

        if (expectedDeadLetter)
        {
            deadLetters.ListForTenant(TenantAlpha).ShouldHaveSingleItem().IsPoison.ShouldBeTrue();
        }
        else
        {
            deadLetters.ListForTenant(TenantAlpha).ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task ThrottledRetryAfterShouldBeCappedAtMailboxIntakeProfileCeiling()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        GraphMailboxIntakeWorker worker = CreateWorker(
            TenantAlpha,
            Pattern(MailboxAlpha),
            new StubGraphSource(_ => Task.FromResult(GraphMailboxFetchResult.Throttled(TimeSpan.FromHours(3)))),
            new RecordingClient(),
            clock);

        MailboxIntakeWorkerResult result = await worker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, "msg-huge-retry-after", null),
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        result.RecoveryClassification.ShouldNotBeNull();
        result.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Retryable);
        result.RecoveryClassification.NextRetryAtUtc.ShouldBe(clock.UtcNow.AddMinutes(15));
    }

    [Fact]
    public async Task RetryableFailureShouldEnforceEightRetryCeilingAndDeadLetterOnExhaustion()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        RecordingClient client = new();
        InMemoryMailboxIntakeDeadLetterStore deadLetters = new();
        InMemoryMailboxIntakeAttemptTracker tracker = new();
        GraphMailboxIntakeWorker worker = CreateWorker(
            TenantAlpha,
            Pattern(MailboxAlpha),
            new StubGraphSource(_ => Task.FromResult(GraphMailboxFetchResult.DependencyOutage())),
            client,
            clock,
            deadLetters,
            tracker);

        GraphMailboxNotification notification = new(MailboxAlpha, "msg-exhaust", null);
        for (int attempt = 1; attempt <= 8; attempt++)
        {
            MailboxIntakeWorkerResult step = await worker.ProcessWithRecoveryAsync(
                notification,
                CorrelationId,
                ExistingSourceIntakeId,
                cancellationToken: TestContext.Current.CancellationToken);

            step.RecoveryClassification.ShouldNotBeNull();
            step.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Retryable);
            step.RecoveryClassification.RetryCount.ShouldBe(attempt);
            step.RecoveryClassification.MaxAutomaticRetries.ShouldBe(8);
            step.RecoveryClassification.NextRetryAtUtc.ShouldNotBeNull();
            TimeSpan delay = step.RecoveryClassification.NextRetryAtUtc!.Value - clock.UtcNow;
            TimeSpan expectedCap = TimeSpan.FromMilliseconds(Math.Min(5000 * Math.Pow(2, attempt - 1), TimeSpan.FromMinutes(15).TotalMilliseconds));
            delay.ShouldBeGreaterThanOrEqualTo(RetryProfileCatalog.MinJitterFloor);
            delay.ShouldBeLessThanOrEqualTo(expectedCap);
            step.DeadLettered.ShouldBeFalse();
        }

        // 9th attempt exhausts the 8-retry ceiling -> Failed + dead-lettered for operations-admin RetryMailboxIntake.
        MailboxIntakeWorkerResult exhausted = await worker.ProcessWithRecoveryAsync(
            notification,
            CorrelationId,
            ExistingSourceIntakeId,
            cancellationToken: TestContext.Current.CancellationToken);

        exhausted.RecoveryClassification.ShouldNotBeNull();
        exhausted.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Failed);
        exhausted.RecoveryClassification.ReasonCode.ShouldBe(ChatBotMessageCodes.RetryExhausted);
        exhausted.RecoveryClassification.RetryCount.ShouldBe(8);
        exhausted.RecoveryClassification.ManualRecoveryCommand.ShouldBe("RetryMailboxIntake");
        exhausted.RecoveryClassification.OwnerRole.ShouldBe("operations-admin");
        exhausted.DeadLettered.ShouldBeTrue();
        client.Submissions.ShouldBeEmpty();

        MailboxIntakeDeadLetterEntry entry = deadLetters.ListForTenant(TenantAlpha).ShouldHaveSingleItem();
        entry.TenantId.ShouldBe(TenantAlpha);
        entry.MailboxId.ShouldBe(MailboxAlpha);
        entry.ProviderMessageId.ShouldBe("msg-exhaust");
        entry.SourceIntakeId.ShouldBe(ExistingSourceIntakeId);
        entry.ManualRecoveryCommand.ShouldBe("RetryMailboxIntake");
        entry.OwnerRole.ShouldBe("operations-admin");
        entry.RetryProfileVersion.ShouldBe(RetryProfileCatalog.VersionV1);
        entry.IsPoison.ShouldBeFalse();
    }

    [Fact]
    public async Task MidFetchLeaseExpiryAndContendedLeaseShouldPreventDuplicateSubmission()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        RecordingClient client = new();
        InMemoryMailboxIntakeAttemptTracker tracker = new();

        // Contended lease held by another worker fails closed without fetching Graph.
        tracker.TryAcquireLease(TenantAlpha, MailboxAlpha, "msg-contended", "worker:other", clock.UtcNow, TimeSpan.FromSeconds(30)).ShouldBeTrue();
        int fetchCalls = 0;
        GraphMailboxIntakeWorker contendedWorker = CreateWorker(
            TenantAlpha,
            Pattern(MailboxAlpha),
            new StubGraphSource(_ =>
            {
                fetchCalls++;
                return Task.FromResult(GraphMailboxFetchResult.Found(Message(MailboxAlpha, "msg-contended")));
            }),
            client,
            clock,
            tracker: tracker);

        MailboxIntakeWorkerResult contended = await contendedWorker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, "msg-contended", null),
            CorrelationId,
            leaseOwner: "worker:second",
            cancellationToken: TestContext.Current.CancellationToken);

        contended.ReasonCode.ShouldBe(ChatBotMessageCodes.WorkflowLeaseExpired);
        contended.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Retryable);
        fetchCalls.ShouldBe(0);
        client.Submissions.ShouldBeEmpty();

        // Mid-fetch lease expiry (clock advances past 30s lease during fetch) stops before submission.
        GraphMailboxIntakeWorker slowWorker = CreateWorker(
            TenantAlpha,
            Pattern(MailboxAlpha),
            new StubGraphSource(_ =>
            {
                clock.UtcNow = clock.UtcNow.AddSeconds(31);
                return Task.FromResult(GraphMailboxFetchResult.Found(Message(MailboxAlpha, "msg-slow-lease")));
            }),
            client,
            clock,
            tracker: tracker);

        MailboxIntakeWorkerResult expired = await slowWorker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, "msg-slow-lease", null),
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        expired.ReasonCode.ShouldBe(ChatBotMessageCodes.WorkflowLeaseExpired);
        expired.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Retryable);
        client.Submissions.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("folder", "JunkEmail", "JunkEmail", null, "sender@example.test", 0)]
    [InlineData("event-kind", "deleted", "Inbox", "deleted", "sender@example.test", 0)]
    [InlineData("sender-domain", "noreply.example.test", "Inbox", "created", "alerts@noreply.example.test", 1)]
    [InlineData("sender-address", "blocked@example.test", "Inbox", "created", "blocked@example.test", 1)]
    public async Task ExplicitExclusionRulesShouldRecordSkippedWithZeroCommandSubmissions(
        string ruleKind,
        string matchValue,
        string folderName,
        string? eventKind,
        string senderAddress,
        int expectedFetchCount)
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        RecordingClient client = new();
        int fetches = 0;
        ControlledMailboxPattern pattern = Pattern(
            MailboxAlpha,
            exclusionRules: [new MailboxExclusionRule($"rule-{ruleKind}", ruleKind, matchValue)]);
        GraphMailboxIntakeWorker worker = CreateWorker(
            TenantAlpha,
            pattern,
            new StubGraphSource(_ =>
            {
                fetches++;
                return Task.FromResult(GraphMailboxFetchResult.Found(Message(MailboxAlpha, "msg-excluded", senderAddress)));
            }),
            client,
            clock);

        MailboxIntakeWorkerResult result = await worker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, "msg-excluded", null, FolderName: folderName, EventKind: eventKind),
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        result.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Skipped);
        result.ReasonCode.ShouldBe(ChatBotMessageCodes.MailboxOutOfScopeSkipped);
        result.RecoveryClassification.ShouldNotBeNull();
        result.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Skipped);
        fetches.ShouldBe(expectedFetchCount);
        client.Submissions.ShouldBeEmpty();
    }

    [Fact]
    public async Task EquivalentDuplicateDeliveryShouldRecordSkippedAndReturnPriorIntakeIdWithoutSecondSubmission()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        RecordingClient client = new();
        InMemoryMailboxIntakeAttemptTracker tracker = new();
        GraphMailboxIntakeWorker worker = CreateWorker(
            TenantAlpha,
            Pattern(MailboxAlpha),
            new StubGraphSource(_ => Task.FromResult(GraphMailboxFetchResult.Found(Message(MailboxAlpha, "msg-dup")))),
            client,
            clock,
            tracker: tracker);

        MailboxIntakeWorkerResult first = await worker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, "msg-dup", "evt-1"),
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        first.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Submitted);
        first.IntakeId.ShouldNotBeNullOrWhiteSpace();
        client.Submissions.Count.ShouldBe(1);

        MailboxIntakeWorkerResult duplicate = await worker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, "msg-dup", "evt-2"),
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        duplicate.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Skipped);
        duplicate.ReasonCode.ShouldBe(ChatBotMessageCodes.DuplicateSuppressed);
        duplicate.PriorIntakeId.ShouldBe(first.IntakeId);
        duplicate.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Skipped);
        client.Submissions.Count.ShouldBe(1);
    }

    [Fact]
    public async Task PoisonExceptionInTenantAlphaShouldQuarantineWithoutAffectingTenantBetaOrSiblingMailbox()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        RecordingClient client = new();
        InMemoryMailboxIntakeDeadLetterStore deadLetters = new();
        InMemoryMailboxIntakeAttemptTracker tracker = new();

        GraphMailboxIntakeWorker poisonWorker = CreateWorker(
            TenantAlpha,
            Pattern(MailboxAlpha),
            new StubGraphSource(_ => throw new InvalidOperationException("Corrupted MIME stream with sensitive-token-123")),
            client,
            clock,
            deadLetters,
            tracker);

        MailboxIntakeWorkerResult poisoned = await poisonWorker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, "msg-poison", null),
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        poisoned.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Recoverable);
        poisoned.ReasonCode.ShouldBe(ChatBotMessageCodes.WorkflowPoisonQuarantined);
        poisoned.IntakeState.ShouldBe(ContractMailboxIntakeOutcomeState.Quarantined);
        poisoned.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Quarantined);
        poisoned.DeadLettered.ShouldBeTrue();
        poisoned.ToString().ShouldNotContain("sensitive-token-123");

        // Unrelated TenantBeta mailbox continues processing normally and sees zero dead-letters from TenantAlpha.
        GraphMailboxIntakeWorker healthyWorker = CreateWorker(
            TenantBeta,
            Pattern(MailboxBeta),
            new StubGraphSource(_ => Task.FromResult(GraphMailboxFetchResult.Found(Message(MailboxBeta, "msg-healthy")))),
            client,
            clock,
            deadLetters,
            tracker);

        MailboxIntakeWorkerResult healthy = await healthyWorker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxBeta, "msg-healthy", null),
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        healthy.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Submitted);
        deadLetters.ListForTenant(TenantAlpha).Count.ShouldBe(1);
        deadLetters.ListForTenant(TenantBeta).ShouldBeEmpty();
        client.Submissions.Count.ShouldBe(1);
    }

    [Fact]
    public async Task SubmitRetryAsyncShouldSubmitTypedRetryMailboxIntakeConvergingOnSourceIntakeId()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        RecordingClient client = new();
        GraphMailboxIntakeWorker worker = CreateWorker(
            TenantAlpha,
            Pattern(MailboxAlpha),
            new StubGraphSource(_ => Task.FromResult(GraphMailboxFetchResult.DependencyOutage())),
            client,
            clock);

        string retryId = MailboxMessageIntakeId.New().Value;
        CommandSubmissionResponse response = await worker.SubmitRetryAsync(
            ExistingSourceIntakeId,
            MailboxAlpha,
            "msg-retry-1",
            ChatBotMessageCodes.GraphThrottled,
            expectedRevision: 1,
            correlationId: CorrelationId,
            retryIntakeId: retryId,
            cancellationToken: TestContext.Current.CancellationToken);

        response.LifecycleState.ShouldBe(GeneratedLifecycleState.Proposed);
        (IChatBotCommand command, string? corr, ContractChatBotSurfaceOrigin origin) = client.Submissions.ShouldHaveSingleItem();
        origin.ShouldBe(ContractChatBotSurfaceOrigin.Worker);
        corr.ShouldBe(CorrelationId);
        ContractRetryMailboxIntake retry = command.ShouldBeOfType<ContractRetryMailboxIntake>();
        retry.RetryIntakeId.ShouldBe(retryId);
        retry.SourceIntakeId.ShouldBe(ExistingSourceIntakeId);
        retry.MailboxId.ShouldBe(MailboxAlpha);
        retry.ProviderMessageId.ShouldBe("msg-retry-1");
        retry.FailureReasonCode.ShouldBe(ChatBotMessageCodes.GraphThrottled);
        retry.ExpectedRevision.ShouldBe(1);
        retry.RetryProfileVersion.ShouldBe(RetryProfileCatalog.VersionV1);
    }

    [Fact]
    public async Task ServerReplayPriorOutcomeShouldReturnSkippedDuplicateWithoutConsumingRateLimit()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        int rateLimitConsumed = 0;
        var replayClient = new CustomSubmitClient((_, corr, _) => Task.FromResult(new CommandSubmissionResponse
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FCM",
            OperationId = ExistingSourceIntakeId,
            CorrelationId = corr ?? CorrelationId,
            LifecycleState = GeneratedLifecycleState.Proposed,
            ReasonCode = ChatBotMessageCode.Duplicate_suppressed,
            PriorOutcome = new PriorCommandOutcome
            {
                OperationId = ExistingSourceIntakeId,
                CommandId = ExistingSourceIntakeId,
                CorrelationId = CorrelationId,
                LifecycleState = GeneratedLifecycleState.Associated,
                ReasonCode = ChatBotMessageCode.Command_accepted,
                RetryEligible = false,
            },
            AcceptedAt = clock.UtcNow,
        }));
        ControlledMailboxPattern pattern = Pattern(MailboxAlpha);
        var intakeHistory = new CountingIntakeHistory(() => rateLimitConsumed++);
        GraphMailboxIntakeWorker worker = new(
            TenantAlpha,
            new SinglePatternProvider(pattern),
            new StubGraphSource(_ => Task.FromResult(GraphMailboxFetchResult.Found(Message(MailboxAlpha, "msg-server-replay")))),
            replayClient,
            clock,
            intakeHistory: intakeHistory);

        MailboxIntakeWorkerResult result = await worker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, "msg-server-replay", "evt-dup"),
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        result.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Skipped);
        result.ReasonCode.ShouldBe(ChatBotMessageCodes.DuplicateSuppressed);
        result.PriorIntakeId.ShouldBe(ExistingSourceIntakeId);
        result.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Skipped);
        rateLimitConsumed.ShouldBe(0);
    }

    [Fact]
    public async Task Gateway4xxRefusalShouldClassifyAsTerminalWithoutBurningRetryBudget()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        InMemoryMailboxIntakeDeadLetterStore deadLetters = new();
        InMemoryMailboxIntakeAttemptTracker tracker = new();
        var rejectingClient = new CustomSubmitClient((_, corr, _) => throw new HexalithChatBotApiException<ProblemDetails>(
            "Contract refused.",
            400,
            null,
            new Dictionary<string, IEnumerable<string>>(StringComparer.Ordinal),
            new ProblemDetails
            {
                Code = ChatBotMessageCodes.DependencyDegraded,
                Status = 400,
                CorrelationId = corr ?? CorrelationId,
                Details = new ProblemDetailsDetails { Visibility = ProblemDetailsDetailsVisibility.Metadata_only },
            },
            innerException: null));
        GraphMailboxIntakeWorker worker = CreateWorker(
            TenantAlpha,
            Pattern(MailboxAlpha),
            new StubGraphSource(_ => Task.FromResult(GraphMailboxFetchResult.Found(Message(MailboxAlpha, "msg-400")))),
            rejectingClient,
            clock,
            deadLetters,
            tracker);

        MailboxIntakeWorkerResult result = await worker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, "msg-400", null),
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        result.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Recoverable);
        result.IntakeState.ShouldBe(ContractMailboxIntakeOutcomeState.Terminal);
        result.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Terminal);
        result.RecoveryClassification.RetryEligible.ShouldBeFalse();
        result.RecoveryClassification.RetryCount.ShouldBe(0);
        result.DeadLettered.ShouldBeFalse();
        deadLetters.ListForTenant(TenantAlpha).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(ContractMailboxSourceControlState.Disabled, ContractMailboxAuthenticityStrictness.Strict, "mailbox_source_disabled")]
    [InlineData(ContractMailboxSourceControlState.Quarantined, ContractMailboxAuthenticityStrictness.Strict, "mailbox_source_quarantined")]
    [InlineData(ContractMailboxSourceControlState.Active, ContractMailboxAuthenticityStrictness.Permissive, "authenticity_strictness_invalid")]
    public async Task GovernanceGateShouldPrecedeExclusionRulesAndLeases(
        ContractMailboxSourceControlState controlState,
        ContractMailboxAuthenticityStrictness strictness,
        string expectedReason)
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        RecordingClient client = new();
        ControlledMailboxPattern pattern = new(
            MailboxAlpha,
            "graph-message-v1",
            ControlState: controlState,
            ActivationState: ContractMailboxSourceActivationState.Active,
            AuthenticityStrictness: strictness,
            ExclusionRules: [new MailboxExclusionRule("junk", "folder", "JunkEmail")]);

        GraphMailboxIntakeWorker worker = CreateWorker(
            TenantAlpha,
            pattern,
            new StubGraphSource(_ => Task.FromResult(GraphMailboxFetchResult.Found(Message(MailboxAlpha, "msg-gov")))),
            client,
            clock);

        MailboxIntakeWorkerResult result = await worker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, "msg-gov", null, FolderName: "JunkEmail"),
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        result.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Recoverable);
        result.ReasonCode.ShouldBe(expectedReason);
        client.Submissions.ShouldBeEmpty();
    }

    [Fact]
    public async Task ContendedActiveLeaseBurstsShouldNotBurnRetryBudgetOrDeadLetter()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        RecordingClient client = new();
        InMemoryMailboxIntakeDeadLetterStore deadLetters = new();
        InMemoryMailboxIntakeAttemptTracker tracker = new();
        tracker.TryAcquireLease(TenantAlpha, MailboxAlpha, "msg-burst", "worker:owner", clock.UtcNow, TimeSpan.FromSeconds(30)).ShouldBeTrue();

        GraphMailboxIntakeWorker worker = CreateWorker(
            TenantAlpha,
            Pattern(MailboxAlpha),
            new StubGraphSource(_ => Task.FromResult(GraphMailboxFetchResult.Found(Message(MailboxAlpha, "msg-burst")))),
            client,
            clock,
            deadLetters,
            tracker);

        for (int i = 0; i < 12; i++)
        {
            MailboxIntakeWorkerResult hit = await worker.ProcessWithRecoveryAsync(
                new GraphMailboxNotification(MailboxAlpha, "msg-burst", null),
                CorrelationId,
                leaseOwner: "worker:contender",
                cancellationToken: TestContext.Current.CancellationToken);

            hit.ReasonCode.ShouldBe(ChatBotMessageCodes.WorkflowLeaseExpired);
            hit.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Retryable);
            hit.RecoveryClassification.RetryCount.ShouldBe(0);
            hit.DeadLettered.ShouldBeFalse();
        }

        deadLetters.ListForTenant(TenantAlpha).ShouldBeEmpty();
    }

    [Fact]
    public async Task UnrecognizedCustomExclusionReasonCodeShouldNormalizeToMailboxOutOfScopeSkipped()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        ControlledMailboxPattern pattern = Pattern(
            MailboxAlpha,
            exclusionRules: [new MailboxExclusionRule("custom-rule", "folder", "JunkEmail", ReasonCode: "custom_spam_reason")]);

        GraphMailboxIntakeWorker worker = CreateWorker(
            TenantAlpha,
            pattern,
            new StubGraphSource(_ => Task.FromResult(GraphMailboxFetchResult.Found(Message(MailboxAlpha, "msg-custom-excl")))),
            new RecordingClient(),
            clock);

        MailboxIntakeWorkerResult result = await worker.ProcessWithRecoveryAsync(
            new GraphMailboxNotification(MailboxAlpha, "msg-custom-excl", null, FolderName: "JunkEmail"),
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        result.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Skipped);
        result.ReasonCode.ShouldBe(ChatBotMessageCodes.MailboxOutOfScopeSkipped);
        result.RecoveryClassification!.State.ShouldBe(ContractRecoveryFailureClassificationState.Skipped);
        result.RecoveryClassification.ReasonCode.ShouldBe(ChatBotMessageCodes.MailboxOutOfScopeSkipped);
    }

    [Fact]
    public void ConstructorShouldRejectUnvalidatedWithMutatedRetryProfileOverride()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        RetryProfileSpecification mutated = RetryProfileCatalog.GetBaseline(Hexalith.ChatBot.Contracts.Enums.RecoveryOperationFamily.MailboxIntake) with
        {
            MaxAutomaticRetries = 99,
        };

        Should.Throw<InvalidOperationException>(() => CreateWorker(
            TenantAlpha,
            Pattern(MailboxAlpha),
            new StubGraphSource(_ => Task.FromResult(GraphMailboxFetchResult.DependencyOutage())),
            new RecordingClient(),
            clock,
            profile: mutated));
    }

    private sealed class CustomSubmitClient(
        Func<IChatBotCommand, string?, ContractChatBotSurfaceOrigin, Task<CommandSubmissionResponse>> onSubmit) : IChatBotClient
    {
        public Task<CommandSubmissionResponse> SubmitAsync(
            IChatBotCommand command,
            string? correlationId = null,
            string? taskId = null,
            ContractChatBotSurfaceOrigin origin = ContractChatBotSurfaceOrigin.Api,
            CancellationToken cancellationToken = default)
            => onSubmit(command, correlationId, origin);

        public Task<OperationStatus> GetOperationStatusAsync(string operationId, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<OperationAuditHistory> GetOperationAuditHistoryAsync(string operationId, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AssociationRoutingStatus> GetAssociationRoutingStatusAsync(string associationId, string? correlationId = null, string? taskId = null, string? intakeId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProjectConversationResponse> GetProjectConversationAsync(string projectId, string? cursor = null, int pageSize = 25, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class CountingIntakeHistory(Action onRecorded) : IMailboxSourceIntakeHistory
    {
        public IReadOnlyList<DateTimeOffset> GetIntakeTimestamps(string tenantRef, string mailboxSourceRef) => [];

        public void RecordIntake(string tenantRef, string mailboxSourceRef, DateTimeOffset capturedAtUtc) => onRecorded();
    }

    private static GraphMailboxIntakeWorker CreateWorker(
        string tenantId,
        ControlledMailboxPattern pattern,
        IGraphMailboxMessageSource source,
        IChatBotClient client,
        IMailboxIntakeClock clock,
        IMailboxIntakeDeadLetterStore? deadLetters = null,
        IMailboxIntakeAttemptTracker? tracker = null,
        RetryProfileSpecification? profile = null)
        => new(
            tenantId,
            new SinglePatternProvider(pattern),
            source,
            client,
            clock,
            deadLetterStore: deadLetters,
            attemptTracker: tracker,
            retryProfile: profile);

    private static ControlledMailboxPattern Pattern(string mailboxId, IReadOnlyList<MailboxExclusionRule>? exclusionRules = null)
        => new(
            mailboxId,
            "graph-message-v1",
            ControlState: ContractMailboxSourceControlState.Active,
            ActivationState: ContractMailboxSourceActivationState.Active,
            AuthenticityStrictness: ContractMailboxAuthenticityStrictness.Strict,
            ExclusionRules: exclusionRules);

    private static GraphMailboxMessage Message(string mailboxId, string providerMessageId, string senderAddress = "sender@example.test")
        => new(
            mailboxId,
            providerMessageId,
            $"<{providerMessageId}@example.test>",
            "conv-001",
            "thread-001",
            new GraphMailboxParticipant(senderAddress, "Sender"),
            Sender: null,
            ReplyTo: [],
            Recipients: [new GraphMailboxRecipient("to", "inbox@example.test", "Inbox")],
            ReceivedAt: new DateTimeOffset(2026, 12, 20, 9, 55, 0, TimeSpan.Zero),
            SentAt: new DateTimeOffset(2026, 12, 20, 9, 54, 0, TimeSpan.Zero),
            CreatedAt: new DateTimeOffset(2026, 12, 20, 9, 53, 0, TimeSpan.Zero),
            SourceTimezone: "UTC",
            Attachments: [],
            InternetMessageHeaders: [],
            ProviderEventId: $"evt-{providerMessageId}");

    private sealed class SinglePatternProvider(ControlledMailboxPattern pattern) : IMailboxConfigurationProvider
    {
        public ValueTask<ControlledMailboxPattern?> ResolvePatternAsync(
            string tenantId,
            string notificationMailboxId,
            CancellationToken cancellationToken)
            => ValueTask.FromResult(
                string.Equals(pattern.MailboxId, notificationMailboxId, StringComparison.Ordinal)
                    ? pattern
                    : null);
    }

    private sealed class FixedClock(DateTimeOffset now) : IMailboxIntakeClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
    }

    private sealed class StubGraphSource(Func<GraphMailboxNotification, Task<GraphMailboxFetchResult>> handler)
        : IGraphMailboxMessageSource
    {
        public ValueTask<GraphMailboxFetchResult> FetchMessageAsync(
            GraphMailboxNotification notification,
            CancellationToken cancellationToken)
            => new(handler(notification));
    }

    private sealed class RecordingClient : IChatBotClient
    {
        public List<(IChatBotCommand Command, string? CorrelationId, ContractChatBotSurfaceOrigin Origin)> Submissions { get; } = [];

        public Task<CommandSubmissionResponse> SubmitAsync(
            IChatBotCommand command,
            string? correlationId = null,
            string? taskId = null,
            ContractChatBotSurfaceOrigin origin = ContractChatBotSurfaceOrigin.Api,
            CancellationToken cancellationToken = default)
        {
            Submissions.Add((command, correlationId, origin));
            return Task.FromResult(new CommandSubmissionResponse
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FCM",
                CorrelationId = correlationId ?? CorrelationId,
                LifecycleState = GeneratedLifecycleState.Proposed,
                AcceptedAt = DateTimeOffset.UtcNow,
            });
        }

        public Task<OperationStatus> GetOperationStatusAsync(string operationId, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<OperationAuditHistory> GetOperationAuditHistoryAsync(string operationId, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AssociationRoutingStatus> GetAssociationRoutingStatusAsync(string associationId, string? correlationId = null, string? taskId = null, string? intakeId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProjectConversationResponse> GetProjectConversationAsync(string projectId, string? cursor = null, int pageSize = 25, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
