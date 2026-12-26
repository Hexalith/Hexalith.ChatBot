using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Recovery;
using System.Text.RegularExpressions;

using GeneratedApiException = Hexalith.ChatBot.Client.Generated.HexalithChatBotApiException;
using GeneratedProblemDetailsApiException = Hexalith.ChatBot.Client.Generated.HexalithChatBotApiException<Hexalith.ChatBot.Client.Generated.ProblemDetails>;

namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// Narrow M365 mailbox intake lane. Concrete Graph calls stay behind <see cref="IGraphMailboxMessageSource"/>;
/// durable writes happen only through <see cref="IChatBotClient"/>.
/// </summary>
public sealed class GraphMailboxIntakeWorker
{
    public const string LeastPrivilegeGraphPermission = "Mail.Read";
    private const string LegacyTenantId = "tenant-default";

    private readonly string _tenantId;
    private readonly IMailboxConfigurationProvider _configurationProvider;
    private readonly IGraphMailboxMessageSource _source;
    private readonly IChatBotClient _client;
    private readonly IMailboxIntakeClock _clock;
    private readonly IMailboxSourceIntakeHistory _intakeHistory;
    private readonly IMailboxIntakeDeadLetterStore _deadLetterStore;
    private readonly IMailboxIntakeAttemptTracker _attemptTracker;
    private readonly RetryProfileSpecification _retryProfile;

    public GraphMailboxIntakeWorker(
        ControlledMailboxPattern pattern,
        IGraphMailboxMessageSource source,
        IChatBotClient client)
        : this(LegacyTenantId, new StaticMailboxConfigurationProvider(RequirePattern(pattern)), source, client)
    {
    }

    public GraphMailboxIntakeWorker(
        string tenantId,
        IMailboxConfigurationProvider configurationProvider,
        IGraphMailboxMessageSource source,
        IChatBotClient client,
        IMailboxIntakeClock? clock = null,
        IMailboxSourceIntakeHistory? intakeHistory = null,
        IMailboxIntakeDeadLetterStore? deadLetterStore = null,
        IMailboxIntakeAttemptTracker? attemptTracker = null,
        RetryProfileSpecification? retryProfile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(configurationProvider);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(client);

        RetryProfileSpecification resolvedProfile = retryProfile ?? RetryProfileCatalog.GetBaseline(RecoveryOperationFamily.MailboxIntake);
        if (resolvedProfile.Family != RecoveryOperationFamily.MailboxIntake)
        {
            throw new InvalidOperationException("Mailbox intake worker requires a MailboxIntake Retry Profile.");
        }

        if (retryProfile is not null)
        {
            RetryProfileCatalog.ValidateOverride(resolvedProfile);
        }

        _tenantId = tenantId;
        _configurationProvider = configurationProvider;
        _source = source;
        _client = client;
        _clock = clock ?? new SystemMailboxIntakeClock();
        _intakeHistory = intakeHistory ?? new InMemoryMailboxSourceIntakeHistory();
        _deadLetterStore = deadLetterStore ?? new InMemoryMailboxIntakeDeadLetterStore();
        _attemptTracker = attemptTracker ?? new InMemoryMailboxIntakeAttemptTracker();
        _retryProfile = resolvedProfile;
    }

    /// <summary>Exposes the tenant-partitioned dead-letter store bound to this worker.</summary>
    public IMailboxIntakeDeadLetterStore DeadLetterStore => _deadLetterStore;

    /// <summary>Exposes the per-partition attempt and lease tracker bound to this worker.</summary>
    public IMailboxIntakeAttemptTracker AttemptTracker => _attemptTracker;

    /// <summary>
    /// Processes a mailbox notification under the declared MailboxIntake Retry Profile v1 with bounded
    /// lease enforcement, explicit out-of-scope skipping, equivalent duplicate convergence, deterministic
    /// full-jitter backoff, ceiling dead-lettering, and poison-work quarantine isolated to this partition.
    /// </summary>
    public async ValueTask<MailboxIntakeWorkerResult> ProcessWithRecoveryAsync(
        GraphMailboxNotification notification,
        string? correlationId = null,
        string? existingSourceIntakeId = null,
        string? leaseOwner = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        string effectiveCorrelationId = ChatBotCorrelationId.TryParse(correlationId, out ChatBotCorrelationId parsedCorrelation)
            ? parsedCorrelation.Value
            : ChatBotCorrelationId.New().Value;
        string operationId = ChatBotOperationId.TryParse(existingSourceIntakeId, out ChatBotOperationId parsedOp)
            ? parsedOp.Value
            : MailboxMessageIntakeId.New().Value;
        string effectiveLeaseOwner = string.IsNullOrWhiteSpace(leaseOwner)
            ? $"worker:{operationId}"
            : leaseOwner;

        ControlledMailboxPattern? pattern = await _configurationProvider
            .ResolvePatternAsync(_tenantId, notification.MailboxId, cancellationToken)
            .ConfigureAwait(false);
        if (pattern is null)
        {
            return ClassifyAndRecordRecovery(
                mailboxId: null,
                providerMessageId: null,
                providerEventId: null,
                existingSourceIntakeId,
                ChatBotMessageCodes.MailboxScopeMismatch,
                effectiveCorrelationId,
                operationId,
                retryAfter: null,
                isPoison: false);
        }

        // Enforce AD-8 authenticity strictness, A6/A13 activation, and FR74 control gates BEFORE
        // exclusion matching, duplicate convergence, or lease acquisition (matching ProcessAsync).
        if (pattern.AuthenticityStrictness is not (MailboxAuthenticityStrictness.Strict or MailboxAuthenticityStrictness.Paranoid))
        {
            return ClassifyAndRecordRecovery(
                pattern.MailboxId, notification.ProviderMessageId, notification.ProviderEventId,
                existingSourceIntakeId, ChatBotMessageCodes.AuthenticityStrictnessInvalid,
                effectiveCorrelationId, operationId, retryAfter: null, isPoison: false);
        }

        if (pattern.ActivationState != MailboxSourceActivationState.Active)
        {
            return ClassifyAndRecordRecovery(
                pattern.MailboxId, notification.ProviderMessageId, notification.ProviderEventId,
                existingSourceIntakeId, SafeActivationReason(pattern.ActivationState, pattern.DegradationReasonCode),
                effectiveCorrelationId, operationId, retryAfter: null, isPoison: false);
        }

        if (pattern.ControlState == MailboxSourceControlState.Disabled)
        {
            return ClassifyAndRecordRecovery(
                pattern.MailboxId, notification.ProviderMessageId, notification.ProviderEventId,
                existingSourceIntakeId, ChatBotMessageCodes.MailboxSourceDisabled,
                effectiveCorrelationId, operationId, retryAfter: null, isPoison: false);
        }

        if (pattern.ControlState == MailboxSourceControlState.Quarantined)
        {
            return ClassifyAndRecordRecovery(
                pattern.MailboxId, notification.ProviderMessageId, notification.ProviderEventId,
                existingSourceIntakeId, ChatBotMessageCodes.MailboxSourceQuarantined,
                effectiveCorrelationId, operationId, retryAfter: null, isPoison: false);
        }

        // Explicit out-of-scope pre-fetch exclusion rules (folder / event-kind) produce Skipped with zero Graph fetch.
        if (TryMatchNotificationExclusion(pattern, notification, out MailboxExclusionRule? preFetchExclusion))
        {
            return BuildSkippedResult(
                pattern.MailboxId,
                notification.ProviderMessageId,
                notification.ProviderEventId,
                preFetchExclusion!.ReasonCode,
                priorIntakeId: null,
                operationId,
                effectiveCorrelationId);
        }

        // Equivalent duplicate already captured for this (tenant, mailbox, providerMessageId) converges without new artifacts.
        if (_attemptTracker.TryGetCapturedIntake(_tenantId, pattern.MailboxId, notification.ProviderMessageId) is { } priorIntakeId)
        {
            return BuildSkippedResult(
                pattern.MailboxId,
                notification.ProviderMessageId,
                notification.ProviderEventId,
                ChatBotMessageCodes.DuplicateSuppressed,
                priorIntakeId,
                operationId,
                effectiveCorrelationId);
        }

        // Active lease contention is not a failed attempt and must not burn retry budget or dead-letter healthy in-flight work.
        if (!_attemptTracker.TryAcquireLease(
                _tenantId,
                pattern.MailboxId,
                notification.ProviderMessageId,
                effectiveLeaseOwner,
                _clock.UtcNow,
                _retryProfile.ActivityLeaseDuration))
        {
            return ClassifyAndRecordRecovery(
                pattern.MailboxId,
                notification.ProviderMessageId,
                notification.ProviderEventId,
                existingSourceIntakeId,
                ChatBotMessageCodes.WorkflowLeaseExpired,
                effectiveCorrelationId,
                operationId,
                retryAfter: null,
                isPoison: false,
                consumeAttempt: false);
        }

        try
        {

            MailboxRateLimitObservation? rateLimitObservation = null;
            if (pattern.RateLimit is { } rateLimit)
            {
                int observed = MailboxRateLimitState.CountInTrailingWindow(
                    _intakeHistory.GetIntakeTimestamps(_tenantId, pattern.MailboxId),
                    _clock.UtcNow,
                    rateLimit.WindowDuration);
                int effectiveBudget = rateLimit.EffectiveBudget;
                if (observed >= effectiveBudget)
                {
                    return ClassifyAndRecordRecovery(
                        pattern.MailboxId, notification.ProviderMessageId, notification.ProviderEventId,
                        existingSourceIntakeId, ChatBotMessageCodes.MailboxSourceRateLimited,
                        effectiveCorrelationId, operationId, retryAfter: null, isPoison: false)
                        with { RateLimit = new MailboxRateLimitObservation(effectiveBudget, observed, Deferred: true) };
                }

                rateLimitObservation = new MailboxRateLimitObservation(effectiveBudget, observed, Deferred: false);
            }

            GraphMailboxFetchResult fetch;
            try
            {
                fetch = await _source.FetchMessageAsync(notification, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return ClassifyAndRecordRecovery(
                    pattern.MailboxId, notification.ProviderMessageId, notification.ProviderEventId,
                    existingSourceIntakeId, ChatBotMessageCodes.WorkflowPoisonQuarantined,
                    effectiveCorrelationId, operationId, retryAfter: null, isPoison: true);
            }

            // Detect lease expiry observed after the Graph fetch returns before mutating any state.
            if (!_attemptTracker.IsLeaseValid(_tenantId, pattern.MailboxId, notification.ProviderMessageId, effectiveLeaseOwner, _clock.UtcNow))
            {
                return ClassifyAndRecordRecovery(
                    pattern.MailboxId, notification.ProviderMessageId, notification.ProviderEventId,
                    existingSourceIntakeId, ChatBotMessageCodes.WorkflowLeaseExpired,
                    effectiveCorrelationId, operationId, retryAfter: null, isPoison: false);
            }

            if (fetch.Kind != GraphMailboxFetchResultKind.Found)
            {
                bool poison = string.Equals(fetch.ReasonCode, ChatBotMessageCodes.WorkflowPoisonQuarantined, StringComparison.Ordinal);
                return ClassifyAndRecordRecovery(
                    pattern.MailboxId, notification.ProviderMessageId, notification.ProviderEventId,
                    existingSourceIntakeId, fetch.ReasonCode,
                    effectiveCorrelationId, operationId, fetch.RetryAfter, poison);
            }

            GraphMailboxMessage message = fetch.Message!;
            if (!MatchesNotificationScope(pattern, notification, message))
            {
                return ClassifyAndRecordRecovery(
                    pattern.MailboxId, notification.ProviderMessageId, notification.ProviderEventId,
                    existingSourceIntakeId, "mailbox_message_scope_mismatch",
                    effectiveCorrelationId, operationId, retryAfter: null, isPoison: false);
            }

            // Post-fetch explicit out-of-scope sender exclusion rule produces Skipped with zero submission.
            if (TryMatchMessageExclusion(pattern, message, out MailboxExclusionRule? messageExclusion))
            {
                return BuildSkippedResult(
                    pattern.MailboxId,
                    notification.ProviderMessageId,
                    ResolveProviderEventId(notification, message),
                    messageExclusion!.ReasonCode,
                    priorIntakeId: null,
                    operationId,
                    effectiveCorrelationId);
            }

            string? effectiveProviderEventId = ResolveProviderEventId(notification, message);
            CaptureMailboxMessageIntake command = ToCommand(pattern, message, effectiveProviderEventId);
            if (!string.IsNullOrWhiteSpace(existingSourceIntakeId) &&
                MailboxMessageIntakeId.TryParse(existingSourceIntakeId, out MailboxMessageIntakeId existingId))
            {
                command = command with { IntakeId = existingId.Value };
            }

            try
            {
                Hexalith.ChatBot.Client.Generated.CommandSubmissionResponse response = await _client
                    .SubmitAsync(command, effectiveCorrelationId, taskId: null, ChatBotSurfaceOrigin.Mailbox, cancellationToken)
                    .ConfigureAwait(false);
                if (response.LifecycleState == Hexalith.ChatBot.Client.Generated.LifecycleState.Skipped ||
                    response.PriorOutcome is not null ||
                    response.ReasonCode == Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Duplicate_suppressed)
                {
                    string priorId = !string.IsNullOrWhiteSpace(response.PriorOutcome?.OperationId)
                        ? response.PriorOutcome.OperationId
                        : !string.IsNullOrWhiteSpace(response.OperationId)
                            ? response.OperationId
                            : command.IntakeId;
                    _attemptTracker.RecordCapturedIntake(_tenantId, pattern.MailboxId, notification.ProviderMessageId, priorId);
                    return BuildSkippedResult(
                        pattern.MailboxId,
                        notification.ProviderMessageId,
                        effectiveProviderEventId,
                        ChatBotMessageCodes.DuplicateSuppressed,
                        priorId,
                        operationId,
                        effectiveCorrelationId);
                }
            }
            catch (GeneratedProblemDetailsApiException ex)
            {
                (string reasonCode, MailboxIntakeOutcomeState state) = ClassifySubmissionFailure(ex.StatusCode, ex.Result?.Code);
                return ClassifyAndRecordRecovery(
                    pattern.MailboxId, notification.ProviderMessageId, effectiveProviderEventId,
                    existingSourceIntakeId, reasonCode, effectiveCorrelationId, operationId, retryAfter: null, isPoison: false,
                    forceTerminal: state == MailboxIntakeOutcomeState.Terminal);
            }
            catch (GeneratedApiException ex)
            {
                (string reasonCode, MailboxIntakeOutcomeState state) = ClassifySubmissionFailure(ex.StatusCode, problemCode: null);
                return ClassifyAndRecordRecovery(
                    pattern.MailboxId, notification.ProviderMessageId, effectiveProviderEventId,
                    existingSourceIntakeId, reasonCode, effectiveCorrelationId, operationId, retryAfter: null, isPoison: false,
                    forceTerminal: state == MailboxIntakeOutcomeState.Terminal);
            }

            if (pattern.RateLimit is not null)
            {
                _intakeHistory.RecordIntake(_tenantId, pattern.MailboxId, _clock.UtcNow);
            }

            _attemptTracker.RecordCapturedIntake(_tenantId, pattern.MailboxId, notification.ProviderMessageId, command.IntakeId);
            MailboxIntakeRecoveryMetadata submittedMetadata = MailboxIntakeRecoveryMetadata.CreateSafe(
                pattern.MailboxId,
                notification.ProviderMessageId,
                effectiveProviderEventId,
                "captured",
                MailboxIntakeOutcomeState.Captured);

            return MailboxIntakeWorkerResult.Submitted(command.IntakeId, submittedMetadata) with { RateLimit = rateLimitObservation };
        }
        finally
        {
            _attemptTracker.ReleaseLease(_tenantId, pattern.MailboxId, notification.ProviderMessageId, effectiveLeaseOwner);
        }
    }

    /// <summary>
    /// Submits a governed <see cref="RetryMailboxIntake"/> command through <see cref="IChatBotClient"/> for a
    /// retryable pre-decision intake failure, converging on <paramref name="sourceIntakeId"/> at <paramref name="expectedRevision"/>.
    /// </summary>
    public async ValueTask<Hexalith.ChatBot.Client.Generated.CommandSubmissionResponse> SubmitRetryAsync(
        string sourceIntakeId,
        string mailboxId,
        string providerMessageId,
        string failureReasonCode,
        long expectedRevision,
        string? correlationId = null,
        string? retryIntakeId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceIntakeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(mailboxId);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerMessageId);
        ArgumentException.ThrowIfNullOrWhiteSpace(failureReasonCode);

        string effectiveRetryId = string.IsNullOrWhiteSpace(retryIntakeId)
            ? MailboxMessageIntakeId.New().Value
            : retryIntakeId;
        RetryMailboxIntake command = new(
            effectiveRetryId,
            sourceIntakeId,
            mailboxId,
            providerMessageId,
            failureReasonCode,
            expectedRevision,
            _retryProfile.Version);

        return await _client
            .SubmitAsync(command, correlationId, taskId: null, ChatBotSurfaceOrigin.Worker, cancellationToken)
            .ConfigureAwait(false);
    }

    private MailboxIntakeWorkerResult BuildSkippedResult(
        string mailboxId,
        string providerMessageId,
        string? providerEventId,
        string reasonCode,
        string? priorIntakeId,
        string operationId,
        string correlationId)
    {
        string normalizedReason = !string.IsNullOrWhiteSpace(reasonCode) &&
            _retryProfile.SkippedReasonCodes.Contains(reasonCode)
            ? reasonCode
            : ChatBotMessageCodes.MailboxOutOfScopeSkipped;
        RecoveryFailureClassification classification = RetryProfileCatalog.Classify(
            RecoveryOperationFamily.MailboxIntake,
            normalizedReason,
            retryCount: 0,
            _tenantId,
            operationId,
            correlationId,
            _clock.UtcNow,
            _retryProfile);
        MailboxIntakeRecoveryMetadata metadata = MailboxIntakeRecoveryMetadata.CreateSafe(
            mailboxId,
            providerMessageId,
            providerEventId,
            classification.ReasonCode,
            MailboxIntakeOutcomeState.Terminal);
        return MailboxIntakeWorkerResult.Skipped(classification.ReasonCode, priorIntakeId, metadata, classification);
    }

    private MailboxIntakeWorkerResult ClassifyAndRecordRecovery(
        string? mailboxId,
        string? providerMessageId,
        string? providerEventId,
        string? sourceIntakeId,
        string reasonCode,
        string correlationId,
        string operationId,
        TimeSpan? retryAfter,
        bool isPoison,
        bool consumeAttempt = true,
        bool forceTerminal = false)
    {
        int priorRetryCount = consumeAttempt && !string.IsNullOrWhiteSpace(mailboxId) && !string.IsNullOrWhiteSpace(providerMessageId)
            ? _attemptTracker.GetRetryCount(_tenantId, mailboxId, providerMessageId)
            : 0;
        RecoveryFailureClassification classification = RetryProfileCatalog.Classify(
            RecoveryOperationFamily.MailboxIntake,
            reasonCode,
            priorRetryCount,
            _tenantId,
            operationId,
            correlationId,
            _clock.UtcNow,
            _retryProfile);

        if (forceTerminal && classification.State == RecoveryFailureClassificationState.Retryable)
        {
            classification = classification with
            {
                State = RecoveryFailureClassificationState.Terminal,
                IsTerminal = true,
                RetryEligible = false,
                NextRetryAtUtc = null,
                NextAction = ChatBotMessageNextActions.Escalate,
                OperationalState = OperationalStatusIndicator.Terminal,
            };
        }

        if (classification.State == RecoveryFailureClassificationState.Retryable &&
            !string.IsNullOrWhiteSpace(mailboxId) &&
            !string.IsNullOrWhiteSpace(providerMessageId))
        {
            int updatedCount = consumeAttempt
                ? _attemptTracker.RecordRetryAttempt(_tenantId, mailboxId, providerMessageId)
                : _attemptTracker.GetRetryCount(_tenantId, mailboxId, providerMessageId);
            DateTimeOffset? nextRetryAt = classification.NextRetryAtUtc;
            if (retryAfter is { } hinted && hinted > TimeSpan.Zero)
            {
                TimeSpan boundedHint = hinted > _retryProfile.MaxBackoff ? _retryProfile.MaxBackoff : hinted;
                if (boundedHint < RetryProfileCatalog.MinJitterFloor)
                {
                    boundedHint = RetryProfileCatalog.MinJitterFloor;
                }

                nextRetryAt = _clock.UtcNow.ToUniversalTime().Add(boundedHint);
            }

            classification = classification with
            {
                RetryCount = updatedCount,
                NextRetryAtUtc = nextRetryAt,
            };
        }

        bool deadLetter = consumeAttempt && (classification.State is RecoveryFailureClassificationState.Failed
            or RecoveryFailureClassificationState.Quarantined
            || isPoison);
        if (deadLetter && !string.IsNullOrWhiteSpace(mailboxId) && !string.IsNullOrWhiteSpace(providerMessageId))
        {
            _deadLetterStore.Record(new MailboxIntakeDeadLetterEntry(
                _tenantId,
                mailboxId,
                providerMessageId,
                sourceIntakeId,
                classification.ReasonCode,
                classification.State,
                classification.RetryCount,
                classification.MaxAutomaticRetries,
                classification.RetryProfileVersion,
                classification.OwnerRole,
                classification.ManualRecoveryCommand,
                correlationId,
                _clock.UtcNow.ToUniversalTime(),
                isPoison || classification.State == RecoveryFailureClassificationState.Quarantined));
        }

        MailboxIntakeOutcomeState outcomeState = classification.State switch
        {
            RecoveryFailureClassificationState.Retryable => MailboxIntakeOutcomeState.Retryable,
            RecoveryFailureClassificationState.Review => MailboxIntakeOutcomeState.Review,
            RecoveryFailureClassificationState.Quarantined => MailboxIntakeOutcomeState.Quarantined,
            _ => MailboxIntakeOutcomeState.Terminal,
        };
        MailboxIntakeRecoveryMetadata metadata = MailboxIntakeRecoveryMetadata.CreateSafe(
            mailboxId,
            providerMessageId,
            providerEventId,
            classification.ReasonCode,
            outcomeState);

        return MailboxIntakeWorkerResult.FromClassification(classification, metadata, outcomeState, deadLetter, sourceIntakeId);
    }

    private static bool TryMatchNotificationExclusion(
        ControlledMailboxPattern pattern,
        GraphMailboxNotification notification,
        out MailboxExclusionRule? matched)
    {
        matched = null;
        if (pattern.ExclusionRules is not { Count: > 0 })
        {
            return false;
        }

        foreach (MailboxExclusionRule rule in pattern.ExclusionRules)
        {
            if (rule is null || string.IsNullOrWhiteSpace(rule.MatchValue))
            {
                continue;
            }

            if (string.Equals(rule.RuleKind, "folder", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(notification.FolderName) &&
                string.Equals(notification.FolderName.Trim(), rule.MatchValue.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                matched = rule;
                return true;
            }

            if (string.Equals(rule.RuleKind, "event-kind", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(notification.EventKind) &&
                string.Equals(notification.EventKind.Trim(), rule.MatchValue.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                matched = rule;
                return true;
            }
        }

        return false;
    }

    private static bool TryMatchMessageExclusion(
        ControlledMailboxPattern pattern,
        GraphMailboxMessage message,
        out MailboxExclusionRule? matched)
    {
        matched = null;
        if (pattern.ExclusionRules is not { Count: > 0 })
        {
            return false;
        }

        string senderAddress = message.From.Address?.Trim() ?? string.Empty;
        int atIndex = senderAddress.LastIndexOf('@');
        string senderDomain = atIndex >= 0 && atIndex < senderAddress.Length - 1
            ? senderAddress[(atIndex + 1)..]
            : string.Empty;

        foreach (MailboxExclusionRule rule in pattern.ExclusionRules)
        {
            if (rule is null || string.IsNullOrWhiteSpace(rule.MatchValue))
            {
                continue;
            }

            if (string.Equals(rule.RuleKind, "sender-address", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(senderAddress) &&
                string.Equals(senderAddress, rule.MatchValue.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                matched = rule;
                return true;
            }

            if (string.Equals(rule.RuleKind, "sender-domain", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(senderDomain) &&
                string.Equals(senderDomain, rule.MatchValue.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                matched = rule;
                return true;
            }
        }

        return false;
    }

    public async ValueTask<MailboxIntakeWorkerResult> ProcessAsync(
        GraphMailboxNotification notification,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);

        ControlledMailboxPattern? pattern = await _configurationProvider
            .ResolvePatternAsync(_tenantId, notification.MailboxId, cancellationToken)
            .ConfigureAwait(false);
        if (pattern is null)
        {
            return FailureResult(
                mailboxId: null,
                providerMessageId: null,
                providerEventId: null,
                "mailbox_scope_mismatch");
        }

        // Closed authenticity strictness check (AD-8): reject permissive or undefined policy BEFORE any Graph fetch.
        if (pattern.AuthenticityStrictness is not (MailboxAuthenticityStrictness.Strict or MailboxAuthenticityStrictness.Paranoid))
        {
            return FailureResult(
                pattern.MailboxId,
                notification.ProviderMessageId,
                notification.ProviderEventId,
                "authenticity_strictness_invalid",
                MailboxIntakeOutcomeState.Terminal);
        }

        // Governed activation gate (R18/AC5/AC6): an inactive, degraded, or A6/A13-blocked mailbox source fails closed
        // before any Graph fetch or CaptureMailboxMessageIntake submission so 0 email records are fetched or persisted.
        if (pattern.ActivationState != MailboxSourceActivationState.Active)
        {
            return FailureResult(
                pattern.MailboxId,
                notification.ProviderMessageId,
                notification.ProviderEventId,
                SafeActivationReason(pattern.ActivationState, pattern.DegradationReasonCode));
        }

        // FR74: a mailbox source disabled under the two-person admin path blocks all future intake before any
        // Graph fetch or CaptureMailboxMessageIntake submission. Existing captured records are untouched.
        if (pattern.ControlState == MailboxSourceControlState.Disabled)
        {
            return FailureResult(
                pattern.MailboxId,
                notification.ProviderMessageId,
                notification.ProviderEventId,
                "mailbox_source_disabled");
        }

        // FR74 (Story 7.13): a mailbox source quarantined under the two-person admin path routes new intake to a
        // contained-for-review outcome before any Graph fetch or CaptureMailboxMessageIntake submission, so no
        // restricted content (body, addresses, attachments) is read. Existing captured records are untouched.
        if (pattern.ControlState == MailboxSourceControlState.Quarantined)
        {
            return FailureResult(
                pattern.MailboxId,
                notification.ProviderMessageId,
                notification.ProviderEventId,
                "mailbox_source_quarantined");
        }

        // Story 7.14 (AC5/AC6): when the Active source carries a rate-limit budget and its trailing-window intake count
        // has reached the bounded limit, defer intake BEFORE any Graph fetch or CaptureMailboxMessageIntake submission
        // — so no restricted content is fetched for a deferred message. Deferral is the retryable/defer path (queued for
        // automatic retry-later, never dropped). The counter is independent per source (NFR30 isolation) and advanced
        // only on a successful capture below. Window age is server-measured UTC against the injected clock.
        MailboxRateLimitObservation? rateLimitObservation = null;
        if (pattern.RateLimit is { } rateLimit)
        {
            int observed = MailboxRateLimitState.CountInTrailingWindow(
                _intakeHistory.GetIntakeTimestamps(_tenantId, pattern.MailboxId),
                _clock.UtcNow,
                rateLimit.WindowDuration);
            int effectiveBudget = rateLimit.EffectiveBudget;
            if (observed >= effectiveBudget)
            {
                return FailureResult(
                    pattern.MailboxId,
                    notification.ProviderMessageId,
                    notification.ProviderEventId,
                    "mailbox_source_rate_limited")
                    with { RateLimit = new MailboxRateLimitObservation(effectiveBudget, observed, Deferred: true) };
            }

            rateLimitObservation = new MailboxRateLimitObservation(effectiveBudget, observed, Deferred: false);
        }

        GraphMailboxFetchResult fetch = await _source.FetchMessageAsync(notification, cancellationToken).ConfigureAwait(false);
        if (fetch.Kind != GraphMailboxFetchResultKind.Found)
        {
            return FailureResult(
                pattern.MailboxId,
                notification.ProviderMessageId,
                notification.ProviderEventId,
                fetch.ReasonCode);
        }

        GraphMailboxMessage message = fetch.Message!;
        if (!MatchesNotificationScope(pattern, notification, message))
        {
            return FailureResult(
                pattern.MailboxId,
                notification.ProviderMessageId,
                notification.ProviderEventId,
                "mailbox_message_scope_mismatch");
        }

        string? effectiveProviderEventId = ResolveProviderEventId(notification, message);
        CaptureMailboxMessageIntake command = ToCommand(pattern, message, effectiveProviderEventId);
        try
        {
            _ = await _client
                .SubmitAsync(command, correlationId, taskId: null, ChatBotSurfaceOrigin.Mailbox, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GeneratedProblemDetailsApiException ex)
        {
            (string reasonCode, MailboxIntakeOutcomeState state) = ClassifySubmissionFailure(ex.StatusCode, ex.Result?.Code);
            return FailureResult(pattern.MailboxId, notification.ProviderMessageId, effectiveProviderEventId, reasonCode, state);
        }
        catch (GeneratedApiException ex)
        {
            (string reasonCode, MailboxIntakeOutcomeState state) = ClassifySubmissionFailure(ex.StatusCode, problemCode: null);
            return FailureResult(pattern.MailboxId, notification.ProviderMessageId, effectiveProviderEventId, reasonCode, state);
        }

        // Advance the per-source trailing-window counter only on a successful capture (Story 7.14). Recorded only when a
        // budget is configured for the source; independent per (tenant × source) so it never affects a sibling.
        if (pattern.RateLimit is not null)
        {
            _intakeHistory.RecordIntake(_tenantId, pattern.MailboxId, _clock.UtcNow);
        }

        MailboxIntakeRecoveryMetadata submittedMetadata = MailboxIntakeRecoveryMetadata.CreateSafe(
            pattern.MailboxId,
            notification.ProviderMessageId,
            effectiveProviderEventId,
            "captured",
            MailboxIntakeOutcomeState.Captured);

        return MailboxIntakeWorkerResult.Submitted(command.IntakeId, submittedMetadata) with { RateLimit = rateLimitObservation };
    }

    private MailboxIntakeWorkerResult FailureResult(
        string? mailboxId,
        string? providerMessageId,
        string? providerEventId,
        string reasonCode,
        MailboxIntakeOutcomeState? overrideState = null)
    {
        MailboxIntakeOutcomeClassification classification = MailboxIntakeOutcomeClassifier.Classify(reasonCode);
        MailboxIntakeOutcomeState effectiveState = overrideState ?? classification.State;
        MailboxIntakeRecoveryMetadata metadata = MailboxIntakeRecoveryMetadata.CreateSafe(
            mailboxId,
            providerMessageId,
            providerEventId,
            classification.ReasonCode,
            effectiveState);

        return MailboxIntakeWorkerResult.Recoverable(
            classification.ReasonCode,
            metadata,
            effectiveState,
            _clock.UtcNow);
    }

    private static bool MatchesNotificationScope(ControlledMailboxPattern pattern, GraphMailboxNotification notification, GraphMailboxMessage message)
        => string.Equals(message.MailboxId, pattern.MailboxId, StringComparison.Ordinal) &&
            string.Equals(message.MailboxId, notification.MailboxId, StringComparison.Ordinal) &&
            string.Equals(message.ProviderMessageId, notification.ProviderMessageId, StringComparison.Ordinal);

    private static (string ReasonCode, MailboxIntakeOutcomeState State) ClassifySubmissionFailure(int statusCode, string? problemCode)
    {
        string? safeCode = SafeRecognizedProblemCode(problemCode);
        if (safeCode is not null)
        {
            MailboxIntakeOutcomeClassification classified = MailboxIntakeOutcomeClassifier.Classify(safeCode);
            // Status 400/401/403/409/422 are non-retryable even if an unrecognized code is sent.
            if (statusCode is 400 or 401 or 403 or 409 or 422 && classified.State == MailboxIntakeOutcomeState.Retryable)
            {
                return (safeCode, MailboxIntakeOutcomeState.Terminal);
            }

            return (classified.ReasonCode, classified.State);
        }

        return statusCode switch
        {
            400 or 422 => ("command_contract_invalid", MailboxIntakeOutcomeState.Terminal),
            409 => ("idempotency_conflict_message_intake", MailboxIntakeOutcomeState.Terminal),
            401 or 403 => ("authorization_denied", MailboxIntakeOutcomeState.Terminal),
            429 or 500 or 502 or 503 or 504 => ("chatbot_submission_recoverable", MailboxIntakeOutcomeState.Retryable),
            _ => ("command_contract_invalid", MailboxIntakeOutcomeState.Terminal),
        };
    }

    private static string? SafeRecognizedProblemCode(string? problemCode)
    {
        if (!MailboxIntakeOutcomeClassifier.IsSafeReasonToken(problemCode))
        {
            return null;
        }

        return problemCode switch
        {
            "command_contract_invalid" or
            "idempotency_conflict_message_intake" or
            "authorization_denied" or
            "authentication_denied" or
            "tenant_missing" or
            "tenant_mismatch" or
            "audit_unavailable" or
            "dependency_degraded" or
            "policy_snapshot_unavailable" or
            "idempotency_outcome_unavailable" or
            "canonical_execution_unavailable" or
            "authenticity_strictness_invalid" or
            "authenticity_review_required" or
            "authenticity_blocked" or
            "consent_basis_missing" or
            "a6_contract_unapproved" or
            "mailbox_source_disabled" or
            "mailbox_source_quarantined" or
            "mailbox_source_rate_limited" or
            "service_client_quarantined" or
            "command_capability_quarantined" or
            "service_client_rate_limited" or
            "command_capability_rate_limited" or
            "chatbot_submission_recoverable" => problemCode,
            _ => null,
        };
    }

    private static string? ResolveProviderEventId(GraphMailboxNotification notification, GraphMailboxMessage message)
    {
        if (!string.IsNullOrWhiteSpace(message.ProviderEventId))
        {
            return message.ProviderEventId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(notification.ProviderEventId))
        {
            return notification.ProviderEventId.Trim();
        }

        return null;
    }

    private static MailboxContentProvenance? BuildContentProvenance(GraphMailboxMessage message)
    {
        if (message.SubjectPresent is null &&
            message.SubjectDigestSha256 is null &&
            message.ContentPresent is null &&
            message.ContentMediaType is null &&
            message.ContentDigestSha256 is null &&
            message.ContentByteLength is null)
        {
            return null;
        }

        bool subjectPresent = message.SubjectPresent ?? !string.IsNullOrWhiteSpace(message.SubjectDigestSha256);
        bool contentPresent = message.ContentPresent ?? !string.IsNullOrWhiteSpace(message.ContentDigestSha256);
        string? normalizedMediaType = contentPresent ? NormalizeMediaTypeEssence(message.ContentMediaType) : null;

        return new MailboxContentProvenance(
            subjectPresent,
            subjectPresent ? message.SubjectDigestSha256?.Trim() : null,
            contentPresent,
            normalizedMediaType,
            contentPresent ? message.ContentDigestSha256?.Trim() : null,
            contentPresent ? message.ContentByteLength : null,
            MailboxContentProvenance.CurrentProvenanceVersion);
    }

    private static string? NormalizeMediaTypeEssence(string? rawMediaType)
    {
        if (string.IsNullOrWhiteSpace(rawMediaType))
        {
            return null;
        }

        int semicolon = rawMediaType.IndexOf(';', StringComparison.Ordinal);
        string essence = (semicolon >= 0 ? rawMediaType[..semicolon] : rawMediaType).Trim().ToLowerInvariant();
        if (essence.Length is < 3 or > 160 ||
            essence.Contains('@', StringComparison.Ordinal))
        {
            return null;
        }

        int slash = essence.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0 || slash == essence.Length - 1 || essence.IndexOf('/', slash + 1) >= 0)
        {
            return null;
        }

        return essence.All(static character =>
            char.IsAsciiLetterOrDigit(character) || character is '/' or '-' or '.' or '+' or '_')
            ? essence
            : null;
    }

    private static string SafeActivationReason(MailboxSourceActivationState state, string? reasonCode)
    {
        if (!string.IsNullOrWhiteSpace(reasonCode) &&
            reasonCode.Length <= 120 &&
            reasonCode.All(static character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-'))
        {
            return reasonCode;
        }

        return state switch
        {
            MailboxSourceActivationState.Inactive => "mailbox_source_inactive",
            MailboxSourceActivationState.Degraded => "mailbox_source_degraded",
            _ => "mailbox_source_activation_blocked",
        };
    }

    private static CaptureMailboxMessageIntake ToCommand(
        ControlledMailboxPattern pattern,
        GraphMailboxMessage message,
        string? effectiveProviderEventId)
    {
        ArgumentNullException.ThrowIfNull(message);

        MailboxParticipantIdentity providerFrom = new(message.From.Address, message.From.DisplayName);
        MailboxParticipantIdentity? providerSender = message.Sender is null
            ? null
            : new MailboxParticipantIdentity(message.Sender.Address, message.Sender.DisplayName);
        MailboxParticipantIdentity authoritySender = IsDifferentParticipant(providerSender, providerFrom)
            ? providerSender!
            : providerFrom;
        MailboxAuthenticityMetadata authenticity = BuildAuthenticityMetadata(pattern, message);

        return new CaptureMailboxMessageIntake(
            MailboxMessageIntakeId.New().Value,
            new MailboxMessageSourceIdentity(
                message.ProviderMessageId,
                message.InternetMessageId,
                message.ConversationId,
                message.ThreadId,
                message.MailboxId,
                authoritySender,
                message.ReceivedAt.ToUniversalTime(),
                message.SentAt?.ToUniversalTime(),
                message.CreatedAt?.ToUniversalTime(),
                message.SourceTimezone,
                pattern.SourceContext,
                SourceSchemaVersion: 1,
                DelegatedSender: BuildDelegatedSender(message, providerFrom, providerSender, authenticity.HeaderInspection.Discrepancies),
                ExternalSender: new MailboxExternalSenderPosture(
                    ExternalSender: true,
                    MailboxPartyResolutionState.Unavailable,
                    ResolvedPartyRef: null,
                    ["external-sender:true", "party-resolution:unavailable"]),
                ProviderEventId: effectiveProviderEventId,
                ContentProvenance: BuildContentProvenance(message)),
            message.Recipients
                .Select(static recipient => new MailboxRecipientIdentity(recipient.Address, recipient.DisplayName, recipient.Kind))
                .ToArray(),
            message.Attachments
                .Select(static attachment => new MailboxAttachmentReference(
                    attachment.ProviderAttachmentId,
                    attachment.Name,
                    attachment.ContentType,
                    attachment.SizeInBytes))
                .ToArray(),
            authenticity,
            pattern.ConsentBasis,
            pattern.DataClassContract);
    }

    private static ControlledMailboxPattern RequirePattern(ControlledMailboxPattern pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        return pattern;
    }

    private sealed class StaticMailboxConfigurationProvider(ControlledMailboxPattern pattern) : IMailboxConfigurationProvider
    {
        public ValueTask<ControlledMailboxPattern?> ResolvePatternAsync(
            string tenantId,
            string notificationMailboxId,
            CancellationToken cancellationToken)
            => ValueTask.FromResult(
                string.Equals(notificationMailboxId, pattern.MailboxId, StringComparison.Ordinal)
                    ? pattern
                    : null);
    }

    private static MailboxAuthenticityMetadata BuildAuthenticityMetadata(ControlledMailboxPattern pattern, GraphMailboxMessage message)
    {
        IReadOnlyList<MailboxSelectedHeaderSnapshot> received = SelectedHeaders(message, "Received");
        IReadOnlyList<MailboxSelectedHeaderSnapshot> authenticationResults = SelectedHeaders(message, "Authentication-Results");
        HeaderAddress from = HeaderAddressValue(message, "From");
        HeaderAddress sender = HeaderAddressValue(message, "Sender");
        HeaderAddress replyTo = HeaderAddressValue(message, "Reply-To");
        HeaderAddress originalSender = HeaderAddressValue(message, "X-Original-Sender");
        IReadOnlyList<MailboxHeaderDiscrepancyKind> discrepancies = Discrepancies(authenticationResults, from, sender, replyTo, originalSender);

        return new MailboxAuthenticityMetadata(
            AuthenticationResults(message, authenticationResults),
            new MailboxHeaderInspectionSnapshot(
                received,
                authenticationResults,
                from.State,
                replyTo.State,
                sender.State,
                originalSender.State,
                discrepancies),
            new MailboxAuthenticityStrictnessPolicySnapshot(
                pattern.AuthenticityStrictness,
                pattern.AuthenticityPolicyVersion,
                pattern.AuthenticityPolicyReasonCode));
    }

    private static MailboxDelegatedSenderSnapshot BuildDelegatedSender(
        GraphMailboxMessage message,
        MailboxParticipantIdentity providerFrom,
        MailboxParticipantIdentity? providerSender,
        IReadOnlyList<MailboxHeaderDiscrepancyKind> headerDiscrepancies)
    {
        bool hasProviderDelegation = IsDifferentParticipant(providerSender, providerFrom);
        MailboxDelegatedSenderState state = hasProviderDelegation
            ? HasHeaderProviderConflict(message, providerFrom, providerSender!) ? MailboxDelegatedSenderState.Ambiguous : MailboxDelegatedSenderState.Delegated
            : providerSender is null ? MailboxDelegatedSenderState.NotSupplied : MailboxDelegatedSenderState.NotDelegated;
        List<string> evidenceRefs = ["provider:from"];
        if (providerSender is not null)
        {
            evidenceRefs.Add("provider:sender");
        }

        evidenceRefs.AddRange(SelectedHeaderEvidenceRefs(message, "From"));
        evidenceRefs.AddRange(SelectedHeaderEvidenceRefs(message, "Sender"));
        evidenceRefs.AddRange(SelectedHeaderEvidenceRefs(message, "Reply-To"));
        evidenceRefs.AddRange(SelectedHeaderEvidenceRefs(message, "X-Original-Sender"));

        return new MailboxDelegatedSenderSnapshot(
            state,
            hasProviderDelegation ? providerSender : null,
            hasProviderDelegation ? providerFrom : null,
            evidenceRefs.Distinct(StringComparer.Ordinal).ToArray(),
            headerDiscrepancies);
    }

    private static bool IsDifferentParticipant(MailboxParticipantIdentity? left, MailboxParticipantIdentity right)
        => left is not null &&
            !string.Equals(left.Address, right.Address, StringComparison.OrdinalIgnoreCase);

    private static bool HasHeaderProviderConflict(
        GraphMailboxMessage message,
        MailboxParticipantIdentity providerFrom,
        MailboxParticipantIdentity providerSender)
    {
        HeaderAddress headerFrom = HeaderAddressValue(message, "From");
        HeaderAddress headerSender = HeaderAddressValue(message, "Sender");
        return (headerFrom.Address is not null && !string.Equals(headerFrom.Address, providerFrom.Address, StringComparison.OrdinalIgnoreCase)) ||
            (headerSender.Address is not null && !string.Equals(headerSender.Address, providerSender.Address, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> SelectedHeaderEvidenceRefs(GraphMailboxMessage message, string name)
    {
        int ordinal = 0;
        foreach (GraphMailboxInternetMessageHeader header in message.InternetMessageHeaders)
        {
            if (string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                yield return $"header:{CanonicalHeaderName(name)}:{ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                ordinal++;
            }
        }
    }

    private static MailboxAuthenticationResultSnapshot AuthenticationResults(
        GraphMailboxMessage message,
        IReadOnlyList<MailboxSelectedHeaderSnapshot> authenticationResults)
    {
        string?[] values = message.InternetMessageHeaders
            .Where(static header => string.Equals(header.Name, "Authentication-Results", StringComparison.OrdinalIgnoreCase))
            .Select(static header => header.Value)
            .ToArray();
        if (values.Length == 0)
        {
            return new MailboxAuthenticationResultSnapshot(
                MailboxAuthenticationVerdictKind.NotSupplied,
                MailboxAuthenticationVerdictKind.NotSupplied,
                MailboxAuthenticationVerdictKind.NotSupplied,
                MailboxAuthenticationVerdictKind.NotSupplied,
                null,
                authenticationResults);
        }

        return new MailboxAuthenticationResultSnapshot(
            Verdict(values, "spf"),
            Verdict(values, "dkim"),
            Verdict(values, "dmarc"),
            Verdict(values, "compauth"),
            SafeReason(values),
            authenticationResults);
    }

    private static MailboxAuthenticationVerdictKind Verdict(
        IReadOnlyList<string?> values,
        string key)
    {
        bool sawMalformedHeader = false;
        MailboxAuthenticationVerdictKind? selected = null;
        foreach (string? value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                sawMalformedHeader = true;
                continue;
            }

            MailboxAuthenticationVerdictKind? parsed = TryVerdict(value, key);
            if (parsed is null)
            {
                continue;
            }

            if (selected is not null && selected.Value != parsed.Value)
            {
                return MailboxAuthenticationVerdictKind.Ambiguous;
            }

            selected = parsed;
        }

        return selected ?? (sawMalformedHeader ? MailboxAuthenticationVerdictKind.Malformed : MailboxAuthenticationVerdictKind.NotSupplied);
    }

    private static MailboxAuthenticationVerdictKind? TryVerdict(string value, string key)
    {
        Match match = Regex.Match(
            value,
            $@"(?:^|[;\s]){Regex.Escape(key)}\s*=\s*(?<value>[A-Za-z0-9_-]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return null;
        }

        return match.Groups["value"].Value.ToLowerInvariant() switch
        {
            "pass" => MailboxAuthenticationVerdictKind.Pass,
            "fail" => MailboxAuthenticationVerdictKind.Fail,
            "softfail" => MailboxAuthenticationVerdictKind.SoftFail,
            "neutral" => MailboxAuthenticationVerdictKind.Neutral,
            "none" => MailboxAuthenticationVerdictKind.None,
            "temperror" => MailboxAuthenticationVerdictKind.TempError,
            "permerror" => MailboxAuthenticationVerdictKind.PermError,
            "bestguesspass" => MailboxAuthenticationVerdictKind.BestGuessPass,
            _ => MailboxAuthenticationVerdictKind.Unknown,
        };
    }

    private static string? SafeReason(IReadOnlyList<string?> values)
    {
        foreach (string? value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            Match match = Regex.Match(
                value,
                @"(?:^|[;\s])reason\s*=\s*(?<value>[A-Za-z0-9_.:-]+)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (match.Success)
            {
                return match.Groups["value"].Value;
            }
        }

        return null;
    }

    private static IReadOnlyList<MailboxSelectedHeaderSnapshot> SelectedHeaders(GraphMailboxMessage message, string name)
    {
        List<MailboxSelectedHeaderSnapshot> selected = [];
        foreach (GraphMailboxInternetMessageHeader header in message.InternetMessageHeaders)
        {
            if (!string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            selected.Add(new MailboxSelectedHeaderSnapshot(
                CanonicalHeaderName(name),
                selected.Count,
                string.IsNullOrWhiteSpace(header.Value) ? MailboxHeaderValueState.Malformed : MailboxHeaderValueState.Supplied));
        }

        return selected;
    }

    private static HeaderAddress HeaderAddressValue(GraphMailboxMessage message, string name)
    {
        GraphMailboxInternetMessageHeader? header = message.InternetMessageHeaders
            .FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        if (header is null)
        {
            return new HeaderAddress(null, MailboxHeaderValueState.NotSupplied);
        }

        string? address = ExtractAddress(header.Value);
        return address is null
            ? new HeaderAddress(null, MailboxHeaderValueState.Malformed)
            : new HeaderAddress(address, MailboxHeaderValueState.Supplied);
    }

    private static string? ExtractAddress(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        Match bracketed = Regex.Match(value, "<(?<address>[^<>\\s]+@[^<>\\s]+)>", RegexOptions.CultureInvariant);
        if (bracketed.Success)
        {
            return bracketed.Groups["address"].Value.ToLowerInvariant();
        }

        string trimmed = value.Trim();
        return Regex.IsMatch(trimmed, "^[^@\\s<>]+@[^@\\s<>]+$", RegexOptions.CultureInvariant)
            ? trimmed.ToLowerInvariant()
            : null;
    }

    private static IReadOnlyList<MailboxHeaderDiscrepancyKind> Discrepancies(
        IReadOnlyList<MailboxSelectedHeaderSnapshot> authenticationResults,
        HeaderAddress from,
        HeaderAddress sender,
        HeaderAddress replyTo,
        HeaderAddress originalSender)
    {
        List<MailboxHeaderDiscrepancyKind> discrepancies = [];
        if (authenticationResults.Count > 1)
        {
            discrepancies.Add(MailboxHeaderDiscrepancyKind.MultipleAuthenticationResults);
        }

        AddMalformed(discrepancies, from, MailboxHeaderDiscrepancyKind.MalformedFrom);
        AddMalformed(discrepancies, sender, MailboxHeaderDiscrepancyKind.MalformedSender);
        AddMalformed(discrepancies, replyTo, MailboxHeaderDiscrepancyKind.MalformedReplyTo);
        AddMalformed(discrepancies, originalSender, MailboxHeaderDiscrepancyKind.MalformedXOriginalSender);
        AddMismatch(discrepancies, from, sender, MailboxHeaderDiscrepancyKind.FromSenderMismatch);
        AddMismatch(discrepancies, from, replyTo, MailboxHeaderDiscrepancyKind.FromReplyToMismatch);
        AddMismatch(discrepancies, sender, replyTo, MailboxHeaderDiscrepancyKind.SenderReplyToMismatch);
        AddMismatch(discrepancies, from, originalSender, MailboxHeaderDiscrepancyKind.FromXOriginalSenderMismatch);
        return discrepancies;
    }

    private static void AddMalformed(List<MailboxHeaderDiscrepancyKind> discrepancies, HeaderAddress header, MailboxHeaderDiscrepancyKind kind)
    {
        if (header.State == MailboxHeaderValueState.Malformed)
        {
            discrepancies.Add(kind);
        }
    }

    private static void AddMismatch(
        List<MailboxHeaderDiscrepancyKind> discrepancies,
        HeaderAddress first,
        HeaderAddress second,
        MailboxHeaderDiscrepancyKind kind)
    {
        if (first.Address is not null &&
            second.Address is not null &&
            !string.Equals(first.Address, second.Address, StringComparison.OrdinalIgnoreCase))
        {
            discrepancies.Add(kind);
        }
    }

    private static string CanonicalHeaderName(string name)
        => name switch
        {
            "Authentication-Results" => "Authentication-Results",
            "Received" => "Received",
            "Reply-To" => "Reply-To",
            "X-Original-Sender" => "X-Original-Sender",
            "Sender" => "Sender",
            "From" => "From",
            _ => name,
        };

    private sealed record HeaderAddress(string? Address, MailboxHeaderValueState State);
}
