using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.Contracts.Recovery;

/// <summary>
/// Executable authority for Story 2.13 Retry Profiles v1 (<c>addendum.md</c> §Retry Profiles, FR65, NFR18)
/// across mailbox intake, participant resolution, association evaluation, projection, and correction propagation.
/// </summary>
public static class RetryProfileCatalog
{
    /// <summary>Approved baseline Retry Profile version recorded in retry audit envelopes.</summary>
    public const string VersionV1 = "retry-profile.v1";

    /// <summary>Minimum non-zero jitter floor for retry backoff scheduling.</summary>
    public static readonly TimeSpan MinJitterFloor = TimeSpan.FromMilliseconds(250);

    private static readonly IReadOnlyDictionary<RecoveryOperationFamily, RetryProfileSpecification> BaselineProfiles =
        new Dictionary<RecoveryOperationFamily, RetryProfileSpecification>
        {
            [RecoveryOperationFamily.MailboxIntake] = new(
                RecoveryOperationFamily.MailboxIntake,
                VersionV1,
                MaxAutomaticRetries: 8,
                InitialBackoff: TimeSpan.FromSeconds(5),
                MaxBackoff: TimeSpan.FromMinutes(15),
                ActivityLeaseDuration: TimeSpan.FromSeconds(30),
                ExhaustionState: RecoveryFailureClassificationState.Failed,
                OwnerRole: "operations-admin",
                ManualRecoveryCommand: nameof(RetryMailboxIntake),
                RetryableReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.GraphThrottled,
                    ChatBotMessageCodes.GraphPartialAccess,
                    ChatBotMessageCodes.GraphDelayedDelivery,
                    ChatBotMessageCodes.GraphSubscriptionExpired,
                    ChatBotMessageCodes.GraphTokenExpired,
                    ChatBotMessageCodes.WorkflowLeaseExpired,
                    ChatBotMessageCodes.DependencyDegraded,
                    ChatBotMessageCodes.AuditUnavailable,
                    ChatBotMessageCodes.MailboxSourceRateLimited,
                    ChatBotMessageCodes.ServiceClientRateLimited,
                    ChatBotMessageCodes.CommandCapabilityRateLimited,
                    ChatBotMessageCodes.RecoverableMailboxDegradation,
                    "graph_transient_error",
                    "chatbot_submission_recoverable",
                    "idempotency_outcome_unavailable",
                    "policy_snapshot_unavailable",
                },
                AlwaysTerminalReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.GraphPermissionRevoked,
                    ChatBotMessageCodes.GraphPermissionDrift,
                    ChatBotMessageCodes.MailboxScopeMismatch,
                    ChatBotMessageCodes.MailboxSourceDisabled,
                    ChatBotMessageCodes.AuthenticityStrictnessInvalid,
                    ChatBotMessageCodes.A6ContractUnapproved,
                    ChatBotMessageCodes.IdempotencyConflictMessageIntake,
                    ChatBotMessageCodes.CommandContractInvalid,
                    ChatBotMessageCodes.AuthorizationDenied,
                    ChatBotMessageCodes.AuthenticationDenied,
                    ChatBotMessageCodes.CanonicalExecutionUnavailable,
                    ChatBotMessageCodes.TerminalFailure,
                    "authenticity_blocked",
                    "authenticity_rejected",
                    "malformed_provider_identity",
                    "mailbox_message_scope_mismatch",
                    "mailbox_source_inactive",
                    "mailbox_source_degraded",
                    "mailbox_source_activation_blocked",
                    "graph_scope_mismatch",
                    "tenant_missing",
                    "tenant_mismatch",
                },
                QuarantineReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.MailboxSourceQuarantined,
                    ChatBotMessageCodes.ServiceClientQuarantined,
                    ChatBotMessageCodes.CommandCapabilityQuarantined,
                    ChatBotMessageCodes.WorkflowPoisonQuarantined,
                    "attachment_quarantined",
                    "unsafe_content_quarantined",
                },
                ReviewReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.ConsentBasisMissing,
                    "authenticity_review_required",
                    "mailbox_authenticity_anomaly",
                    "delegated_sender_ambiguous",
                },
                SkippedReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.DuplicateSuppressed,
                    ChatBotMessageCodes.MailboxOutOfScopeSkipped,
                    ChatBotMessageCodes.AssociationSkipped,
                    "duplicate_provider_message",
                }),

            [RecoveryOperationFamily.ParticipantResolution] = new(
                RecoveryOperationFamily.ParticipantResolution,
                VersionV1,
                MaxAutomaticRetries: 3,
                InitialBackoff: TimeSpan.FromSeconds(2),
                MaxBackoff: TimeSpan.FromMinutes(2),
                ActivityLeaseDuration: TimeSpan.FromSeconds(30),
                ExhaustionState: RecoveryFailureClassificationState.Review,
                OwnerRole: "project-admin",
                ManualRecoveryCommand: nameof(ResumeParticipantResolutionReview),
                RetryableReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.ParticipantDirectoryDegraded,
                    ChatBotMessageCodes.DependencyDegraded,
                    ChatBotMessageCodes.AuditUnavailable,
                    ChatBotMessageCodes.WorkflowLeaseExpired,
                },
                AlwaysTerminalReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.UnauthorizedParticipant,
                    ChatBotMessageCodes.AuthorizationDenied,
                    ChatBotMessageCodes.CommandContractInvalid,
                    ChatBotMessageCodes.IdempotencyConflictParticipantResolution,
                    ChatBotMessageCodes.TerminalFailure,
                },
                QuarantineReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.WorkflowPoisonQuarantined,
                    "participant_quarantined",
                },
                ReviewReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.UnresolvedParticipant,
                },
                SkippedReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.DuplicateSuppressed,
                }),

            [RecoveryOperationFamily.AssociationEvaluation] = new(
                RecoveryOperationFamily.AssociationEvaluation,
                VersionV1,
                MaxAutomaticRetries: 3,
                InitialBackoff: TimeSpan.FromSeconds(2),
                MaxBackoff: TimeSpan.FromMinutes(2),
                ActivityLeaseDuration: TimeSpan.FromSeconds(30),
                ExhaustionState: RecoveryFailureClassificationState.Failed,
                OwnerRole: "project-admin",
                ManualRecoveryCommand: nameof(ReprocessEmailAssociation),
                RetryableReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.AssociationScorerUnavailable,
                    ChatBotMessageCodes.AssociationContextUnavailable,
                    ChatBotMessageCodes.DependencyDegraded,
                    ChatBotMessageCodes.AuditUnavailable,
                    ChatBotMessageCodes.WorkflowLeaseExpired,
                },
                AlwaysTerminalReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.AuthorizationDenied,
                    ChatBotMessageCodes.AssociationAlreadyDecided,
                    ChatBotMessageCodes.AssociationDecisionRejected,
                    ChatBotMessageCodes.AssociationFailed,
                    ChatBotMessageCodes.AssociationUnauthorizedProjectSuppressed,
                    ChatBotMessageCodes.CommandContractInvalid,
                    ChatBotMessageCodes.IdempotencyConflictAssociationScoring,
                    ChatBotMessageCodes.IdempotencyConflictAssociationDecision,
                    ChatBotMessageCodes.TerminalFailure,
                },
                QuarantineReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.WorkflowPoisonQuarantined,
                },
                ReviewReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.AssociationAmbiguousRouted,
                    ChatBotMessageCodes.AssociationDecisionNeedsReview,
                    ChatBotMessageCodes.AssociationDecisionDeferred,
                    ChatBotMessageCodes.AssociationConflictingDeterministicEvidence,
                    ChatBotMessageCodes.AssociationScorerFailedClosed,
                    ChatBotMessageCodes.AssociationEvidenceExpired,
                    ChatBotMessageCodes.AssociationStaleEvidence,
                },
                SkippedReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.DuplicateSuppressed,
                    ChatBotMessageCodes.MailboxOutOfScopeSkipped,
                    ChatBotMessageCodes.AssociationSkipped,
                }),

            [RecoveryOperationFamily.Projection] = new(
                RecoveryOperationFamily.Projection,
                VersionV1,
                MaxAutomaticRetries: 20,
                InitialBackoff: TimeSpan.FromSeconds(5),
                MaxBackoff: TimeSpan.FromMinutes(5),
                ActivityLeaseDuration: TimeSpan.FromSeconds(30),
                ExhaustionState: RecoveryFailureClassificationState.Failed,
                OwnerRole: "operations-admin",
                ManualRecoveryCommand: "RebuildAuditProjection",
                RetryableReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.ProjectionRetryable,
                    ChatBotMessageCodes.DependencyDegraded,
                    ChatBotMessageCodes.AuditUnavailable,
                    ChatBotMessageCodes.WorkflowLeaseExpired,
                },
                AlwaysTerminalReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.AuthorizationDenied,
                    ChatBotMessageCodes.CommandContractInvalid,
                    ChatBotMessageCodes.TerminalFailure,
                    "audit_hash_verification_failed",
                },
                QuarantineReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.WorkflowPoisonQuarantined,
                },
                ReviewReasonCodes: new HashSet<string>(StringComparer.Ordinal),
                SkippedReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.DuplicateSuppressed,
                }),

            [RecoveryOperationFamily.CorrectionPropagation] = new(
                RecoveryOperationFamily.CorrectionPropagation,
                VersionV1,
                MaxAutomaticRetries: 4,
                InitialBackoff: TimeSpan.FromSeconds(2),
                MaxBackoff: TimeSpan.FromMinutes(2),
                ActivityLeaseDuration: TimeSpan.FromSeconds(30),
                ExhaustionState: RecoveryFailureClassificationState.Failed,
                OwnerRole: "operations",
                ManualRecoveryCommand: nameof(RequestFailedWorkflowRetry),
                RetryableReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.AssociationCorrectionStoreUnavailable,
                    ChatBotMessageCodes.AssociationCorrectionProjectionUnavailable,
                    ChatBotMessageCodes.AssociationCorrectionAuditUnavailable,
                    ChatBotMessageCodes.AssociationCorrectionWorkflowUnavailable,
                    ChatBotMessageCodes.MemoriesCorrectionTimedOut,
                    ChatBotMessageCodes.DependencyDegraded,
                    ChatBotMessageCodes.AuditUnavailable,
                    ChatBotMessageCodes.WorkflowLeaseExpired,
                    "association_correction_lease_expired",
                },
                AlwaysTerminalReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.AuthorizationDenied,
                    ChatBotMessageCodes.AssociationCorrectionPolicyBlocked,
                    ChatBotMessageCodes.AssociationCorrectionInvalidLifecycle,
                    ChatBotMessageCodes.AssociationCorrectionStaleSourceVersion,
                    ChatBotMessageCodes.AssociationCorrectionStaleEvidence,
                    ChatBotMessageCodes.AssociationCorrectionTargetUnauthorizedSuppressed,
                    ChatBotMessageCodes.AssociationCorrectionPropagationFailed,
                    ChatBotMessageCodes.MemoriesCorrectionFailed,
                    ChatBotMessageCodes.MemoriesCorrectionInvalidStatus,
                    ChatBotMessageCodes.M0StoreInvalidationFailed,
                    ChatBotMessageCodes.VectorReindexFailed,
                    ChatBotMessageCodes.TerminalFailure,
                },
                QuarantineReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.WorkflowPoisonQuarantined,
                },
                ReviewReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.AssociationCorrectionPropagationDelayed,
                    ChatBotMessageCodes.VectorReindexSloExceeded,
                },
                SkippedReasonCodes: new HashSet<string>(StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.DuplicateSuppressed,
                }),
        };

    /// <summary>Gets all baseline Retry Profile v1 specifications.</summary>
    public static IReadOnlyDictionary<RecoveryOperationFamily, RetryProfileSpecification> All => BaselineProfiles;

    /// <summary>Returns the baseline Retry Profile v1 specification for the given family.</summary>
    /// <param name="family">The workflow family.</param>
    /// <returns>The authoritative baseline <see cref="RetryProfileSpecification"/>.</returns>
    public static RetryProfileSpecification GetBaseline(RecoveryOperationFamily family)
        => BaselineProfiles.TryGetValue(family, out RetryProfileSpecification? spec)
            ? spec
            : throw new ArgumentOutOfRangeException(nameof(family), family, "Unsupported recovery operation family.");

    /// <summary>
    /// Validates and constructs a tenant/deployment override profile. Per NFR18 and <c>addendum.md</c> §Retry Profiles,
    /// overrides may reduce ceilings or make retryable reasons terminal, but cannot raise ceilings, relax caps,
    /// change to an unapproved version, or make a terminal/unknown reason retryable.
    /// </summary>
    /// <param name="family">The workflow family.</param>
    /// <param name="version">Must match <see cref="VersionV1"/>.</param>
    /// <param name="maxAutomaticRetries">Optional stricter ceiling in <c>[0, baseline.MaxAutomaticRetries]</c>.</param>
    /// <param name="initialBackoff">Optional initial backoff within baseline cap.</param>
    /// <param name="maxBackoff">Optional stricter backoff cap in <c>(0, baseline.MaxBackoff]</c>.</param>
    /// <param name="additionalTerminalReasons">Optional retryable reasons downgraded to terminal.</param>
    /// <returns>A validated stricter-or-equal <see cref="RetryProfileSpecification"/>.</returns>
    public static RetryProfileSpecification CreateValidatedOverride(
        RecoveryOperationFamily family,
        string version,
        int? maxAutomaticRetries = null,
        TimeSpan? initialBackoff = null,
        TimeSpan? maxBackoff = null,
        IEnumerable<string>? additionalTerminalReasons = null)
    {
        RetryProfileSpecification baseline = GetBaseline(family);
        if (!string.Equals(version, VersionV1, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Retry profile version '{version}' is not approved.");
        }

        int resolvedMaxRetries = maxAutomaticRetries ?? baseline.MaxAutomaticRetries;
        if (resolvedMaxRetries < 0 || resolvedMaxRetries > baseline.MaxAutomaticRetries)
        {
            throw new InvalidOperationException(
                $"MaxAutomaticRetries ({resolvedMaxRetries}) must be between 0 and {baseline.MaxAutomaticRetries} for {family}.");
        }

        TimeSpan resolvedMaxBackoff = maxBackoff ?? baseline.MaxBackoff;
        if (resolvedMaxBackoff <= TimeSpan.Zero || resolvedMaxBackoff > baseline.MaxBackoff)
        {
            throw new InvalidOperationException(
                $"MaxBackoff ({resolvedMaxBackoff}) must be within (0, {baseline.MaxBackoff}] for {family}.");
        }

        TimeSpan resolvedInitial = initialBackoff ?? baseline.InitialBackoff;
        if (resolvedInitial <= TimeSpan.Zero || resolvedInitial > resolvedMaxBackoff)
        {
            throw new InvalidOperationException(
                $"InitialBackoff ({resolvedInitial}) must be within (0, {resolvedMaxBackoff}] for {family}.");
        }

        HashSet<string> retryable = new(baseline.RetryableReasonCodes, StringComparer.Ordinal);
        HashSet<string> terminal = new(baseline.AlwaysTerminalReasonCodes, StringComparer.Ordinal);
        if (additionalTerminalReasons is not null)
        {
            foreach (string code in additionalTerminalReasons)
            {
                if (!string.IsNullOrWhiteSpace(code))
                {
                    retryable.Remove(code);
                    terminal.Add(code);
                }
            }
        }

        return baseline with
        {
            MaxAutomaticRetries = resolvedMaxRetries,
            InitialBackoff = resolvedInitial,
            MaxBackoff = resolvedMaxBackoff,
            RetryableReasonCodes = retryable,
            AlwaysTerminalReasonCodes = terminal,
        };
    }

    /// <summary>
    /// Validates an externally supplied <see cref="RetryProfileSpecification"/> against the approved
    /// baseline for its family, ensuring version approval, ceiling monotonicity, backoff/lease bounds,
    /// and that no terminal or non-baseline reason was promoted to retryable (NFR18).
    /// </summary>
    /// <param name="profile">The profile to validate.</param>
    public static void ValidateOverride(RetryProfileSpecification profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        RetryProfileSpecification baseline = GetBaseline(profile.Family);
        if (!string.Equals(profile.Version, VersionV1, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Retry profile version '{profile.Version}' is not approved.");
        }

        if (profile.MaxAutomaticRetries < 0 || profile.MaxAutomaticRetries > baseline.MaxAutomaticRetries)
        {
            throw new InvalidOperationException(
                $"MaxAutomaticRetries ({profile.MaxAutomaticRetries}) must be between 0 and {baseline.MaxAutomaticRetries} for {profile.Family}.");
        }

        if (profile.MaxBackoff <= TimeSpan.Zero || profile.MaxBackoff > baseline.MaxBackoff)
        {
            throw new InvalidOperationException(
                $"MaxBackoff ({profile.MaxBackoff}) must be within (0, {baseline.MaxBackoff}] for {profile.Family}.");
        }

        if (profile.InitialBackoff <= TimeSpan.Zero || profile.InitialBackoff > profile.MaxBackoff)
        {
            throw new InvalidOperationException(
                $"InitialBackoff ({profile.InitialBackoff}) must be within (0, {profile.MaxBackoff}] for {profile.Family}.");
        }

        if (profile.ActivityLeaseDuration <= TimeSpan.Zero || profile.ActivityLeaseDuration > baseline.ActivityLeaseDuration)
        {
            throw new InvalidOperationException(
                $"ActivityLeaseDuration ({profile.ActivityLeaseDuration}) must be within (0, {baseline.ActivityLeaseDuration}] for {profile.Family}.");
        }

        if (profile.RetryableReasonCodes is null)
        {
            throw new InvalidOperationException("RetryableReasonCodes cannot be null.");
        }

        foreach (string retryable in profile.RetryableReasonCodes)
        {
            if (!baseline.RetryableReasonCodes.Contains(retryable) ||
                baseline.AlwaysTerminalReasonCodes.Contains(retryable))
            {
                throw new InvalidOperationException(
                    $"Retry profile override for {profile.Family} cannot promote '{retryable}' to retryable.");
            }
        }
    }

    /// <summary>
    /// Computes deterministic exponential backoff with full jitter uniformly distributed in <c>[0, capped]</c>
    /// (floored to <see cref="MinJitterFloor"/> when <paramref name="spec"/> permits delay), partitioned by tenant
    /// and operation identity to prevent synchronized retry storms across tenants.
    /// </summary>
    /// <param name="spec">The active Retry Profile specification.</param>
    /// <param name="tenantId">Tenant identifier for jitter partitioning.</param>
    /// <param name="operationId">Operation or workflow identifier.</param>
    /// <param name="retryAttemptNumber">1-based retry attempt index (1..MaxAutomaticRetries).</param>
    /// <returns>The bounded full-jitter delay.</returns>
    public static TimeSpan ComputeFullJitterBackoff(
        RetryProfileSpecification spec,
        string tenantId,
        string operationId,
        int retryAttemptNumber)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);

        int exponent = Math.Clamp(retryAttemptNumber - 1, 0, 10);
        double uncappedMs = spec.InitialBackoff.TotalMilliseconds * Math.Pow(2, exponent);
        double cappedMs = Math.Min(uncappedMs, spec.MaxBackoff.TotalMilliseconds);
        if (cappedMs <= 0)
        {
            return TimeSpan.Zero;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{spec.Version}|{spec.Family}|{tenantId}|{operationId}|{retryAttemptNumber}"));
        ulong sample = BinaryPrimitives.ReadUInt64LittleEndian(hash);
        double unit = sample / (double)ulong.MaxValue;
        double jitteredMs = unit * cappedMs;
        double floorMs = Math.Min(MinJitterFloor.TotalMilliseconds, cappedMs);
        return TimeSpan.FromMilliseconds(Math.Max(floorMs, jitteredMs));
    }

    /// <summary>
    /// Classifies a failure or non-happy outcome across any governed workflow family into one of the seven
    /// closed <see cref="RecoveryFailureClassificationState"/> values with bounded backoff, ceiling, owner,
    /// next action, and operational status. Unrecognized reasons fail closed as <see cref="RecoveryFailureClassificationState.Terminal"/>.
    /// </summary>
    /// <param name="family">The workflow family.</param>
    /// <param name="reasonCode">The typed reason code.</param>
    /// <param name="retryCount">Automatic retries already performed (0 for initial attempt failure).</param>
    /// <param name="tenantId">Tenant identifier.</param>
    /// <param name="operationId">Operation or workflow ULID.</param>
    /// <param name="correlationId">Correlation ULID.</param>
    /// <param name="observedAtUtc">Current server UTC instant.</param>
    /// <param name="overrideProfile">Optional validated stricter profile.</param>
    /// <param name="predecessorOperationId">Optional predecessor ULID.</param>
    /// <param name="successorOperationId">Optional successor ULID.</param>
    /// <param name="isPendingWork">True when classifying an active pending item before failure.</param>
    /// <returns>A complete <see cref="RecoveryFailureClassification"/>.</returns>
    public static RecoveryFailureClassification Classify(
        RecoveryOperationFamily family,
        string? reasonCode,
        int retryCount,
        string tenantId,
        string operationId,
        string correlationId,
        DateTimeOffset observedAtUtc,
        RetryProfileSpecification? overrideProfile = null,
        string? predecessorOperationId = null,
        string? successorOperationId = null,
        bool isPendingWork = false)
    {
        RetryProfileSpecification profile = overrideProfile ?? GetBaseline(family);
        if (profile.Family != family)
        {
            throw new InvalidOperationException($"Retry profile family '{profile.Family}' does not match '{family}'.");
        }

        if (overrideProfile is not null)
        {
            ValidateOverride(overrideProfile);
        }

        int boundedRetryCount = Math.Max(0, retryCount);
        string safeReason = MailboxIntakeOutcomeClassifier.IsSafeReasonToken(reasonCode)
            ? reasonCode!
            : ChatBotMessageCodes.TerminalFailure;
        string catalogReason = ChatBotMessageCatalog.IsKnown(safeReason)
            ? safeReason
            : ResolveCatalogFallback(safeReason, family);

        if (isPendingWork)
        {
            return new RecoveryFailureClassification(
                family,
                RecoveryFailureClassificationState.Pending,
                catalogReason,
                boundedRetryCount,
                profile.MaxAutomaticRetries,
                profile.Version,
                profile.OwnerRole,
                ChatBotMessageNextActions.None,
                ManualRecoveryCommand: null,
                operationId,
                correlationId,
                IsTerminal: false,
                RetryEligible: false,
                OperationalState: OperationalStatusIndicator.Waiting,
                PredecessorOperationId: predecessorOperationId,
                SuccessorOperationId: successorOperationId);
        }

        if (profile.SkippedReasonCodes.Contains(safeReason))
        {
            return new RecoveryFailureClassification(
                family,
                RecoveryFailureClassificationState.Skipped,
                catalogReason,
                boundedRetryCount,
                profile.MaxAutomaticRetries,
                profile.Version,
                profile.OwnerRole,
                ChatBotMessageNextActions.None,
                ManualRecoveryCommand: family == RecoveryOperationFamily.AssociationEvaluation ? nameof(ReprocessEmailAssociation) : null,
                operationId,
                correlationId,
                IsTerminal: true,
                RetryEligible: false,
                OperationalState: OperationalStatusIndicator.Terminal,
                PredecessorOperationId: predecessorOperationId,
                SuccessorOperationId: successorOperationId);
        }

        if (profile.QuarantineReasonCodes.Contains(safeReason))
        {
            return new RecoveryFailureClassification(
                family,
                RecoveryFailureClassificationState.Quarantined,
                catalogReason,
                boundedRetryCount,
                profile.MaxAutomaticRetries,
                profile.Version,
                ResolveQuarantineOwner(family, safeReason, profile.OwnerRole),
                ChatBotMessageNextActions.Escalate,
                ManualRecoveryCommand: profile.ManualRecoveryCommand,
                operationId,
                correlationId,
                IsTerminal: false,
                RetryEligible: false,
                OperationalState: OperationalStatusIndicator.Blocked,
                PredecessorOperationId: predecessorOperationId,
                SuccessorOperationId: successorOperationId);
        }

        if (profile.ReviewReasonCodes.Contains(safeReason))
        {
            bool stale = safeReason is ChatBotMessageCodes.AssociationEvidenceExpired
                or ChatBotMessageCodes.AssociationStaleEvidence
                or ChatBotMessageCodes.AssociationCorrectionPropagationDelayed
                or ChatBotMessageCodes.VectorReindexSloExceeded;
            string? recoveryCommand = safeReason == ChatBotMessageCodes.AssociationDecisionDeferred
                ? nameof(ResumeEmailAssociationReview)
                : family == RecoveryOperationFamily.ParticipantResolution
                    ? nameof(ResumeParticipantResolutionReview)
                    : null;
            return new RecoveryFailureClassification(
                family,
                RecoveryFailureClassificationState.Review,
                catalogReason,
                boundedRetryCount,
                profile.MaxAutomaticRetries,
                profile.Version,
                ResolveReviewOwner(family, safeReason, profile.OwnerRole),
                stale ? ChatBotMessageNextActions.ReviewSourceEvidence : ChatBotMessageNextActions.Escalate,
                ManualRecoveryCommand: recoveryCommand,
                operationId,
                correlationId,
                IsTerminal: false,
                RetryEligible: false,
                OperationalState: stale ? OperationalStatusIndicator.Stale : OperationalStatusIndicator.Waiting,
                PredecessorOperationId: predecessorOperationId,
                SuccessorOperationId: successorOperationId);
        }

        if (profile.AlwaysTerminalReasonCodes.Contains(safeReason) || !profile.RetryableReasonCodes.Contains(safeReason))
        {
            bool allowsSuccessor = family == RecoveryOperationFamily.AssociationEvaluation &&
                safeReason is ChatBotMessageCodes.AssociationDecisionRejected or ChatBotMessageCodes.AssociationFailed;
            return new RecoveryFailureClassification(
                family,
                RecoveryFailureClassificationState.Terminal,
                catalogReason,
                boundedRetryCount,
                profile.MaxAutomaticRetries,
                profile.Version,
                ResolveTerminalOwner(family, safeReason, profile.OwnerRole),
                ChatBotMessageNextActions.Escalate,
                ManualRecoveryCommand: allowsSuccessor ? nameof(ReprocessEmailAssociation) : null,
                operationId,
                correlationId,
                IsTerminal: true,
                RetryEligible: false,
                OperationalState: OperationalStatusIndicator.Terminal,
                PredecessorOperationId: predecessorOperationId,
                SuccessorOperationId: successorOperationId);
        }

        // Retryable reason code: enforce ceiling strictly.
        if (boundedRetryCount >= profile.MaxAutomaticRetries)
        {
            bool exhaustedIsTerminal = profile.ExhaustionState == RecoveryFailureClassificationState.Failed;
            return new RecoveryFailureClassification(
                family,
                profile.ExhaustionState,
                ChatBotMessageCodes.RetryExhausted,
                boundedRetryCount,
                profile.MaxAutomaticRetries,
                profile.Version,
                profile.OwnerRole,
                ChatBotMessageNextActions.Escalate,
                ManualRecoveryCommand: profile.ManualRecoveryCommand,
                operationId,
                correlationId,
                IsTerminal: exhaustedIsTerminal,
                RetryEligible: false,
                OperationalState: exhaustedIsTerminal ? OperationalStatusIndicator.Terminal : OperationalStatusIndicator.Blocked,
                PredecessorOperationId: predecessorOperationId,
                SuccessorOperationId: successorOperationId);
        }

        TimeSpan delay = ComputeFullJitterBackoff(profile, tenantId, operationId, boundedRetryCount + 1);
        return new RecoveryFailureClassification(
            family,
            RecoveryFailureClassificationState.Retryable,
            catalogReason,
            boundedRetryCount,
            profile.MaxAutomaticRetries,
            profile.Version,
            ResolveRetryableOwner(family, safeReason, profile.OwnerRole),
            ChatBotMessageNextActions.RetryLater,
            ManualRecoveryCommand: profile.ManualRecoveryCommand,
            operationId,
            correlationId,
            IsTerminal: false,
            RetryEligible: true,
            OperationalState: OperationalStatusIndicator.Waiting,
            NextRetryAtUtc: observedAtUtc.ToUniversalTime().Add(delay),
            PredecessorOperationId: predecessorOperationId,
            SuccessorOperationId: successorOperationId);
    }

    private static string ResolveCatalogFallback(string rawCode, RecoveryOperationFamily family) => rawCode switch
    {
        "duplicate_provider_message" => ChatBotMessageCodes.DuplicateSuppressed,
        "graph_transient_error" or "chatbot_submission_recoverable" => ChatBotMessageCodes.RecoverableMailboxDegradation,
        "idempotency_outcome_unavailable" or "policy_snapshot_unavailable" => ChatBotMessageCodes.DependencyDegraded,
        "association_correction_lease_expired" => ChatBotMessageCodes.WorkflowLeaseExpired,
        "authenticity_review_required" or "mailbox_authenticity_anomaly" or "delegated_sender_ambiguous" => ChatBotMessageCodes.DegradedMailbox,
        "attachment_quarantined" or "unsafe_content_quarantined" => ChatBotMessageCodes.FailedAttachment,
        "participant_quarantined" => ChatBotMessageCodes.UnauthorizedParticipant,
        _ => family == RecoveryOperationFamily.MailboxIntake ? ChatBotMessageCodes.TerminalFailure : ChatBotMessageCodes.TerminalFailure,
    };

    private static string ResolveRetryableOwner(RecoveryOperationFamily family, string reasonCode, string defaultOwner) => reasonCode switch
    {
        ChatBotMessageCodes.GraphSubscriptionExpired or ChatBotMessageCodes.GraphTokenExpired => "mailbox-admin",
        _ => defaultOwner,
    };

    private static string ResolveQuarantineOwner(RecoveryOperationFamily family, string reasonCode, string defaultOwner) => reasonCode switch
    {
        ChatBotMessageCodes.MailboxSourceQuarantined or "attachment_quarantined" or "unsafe_content_quarantined" => "mailbox-admin",
        ChatBotMessageCodes.ServiceClientQuarantined or ChatBotMessageCodes.CommandCapabilityQuarantined => "tenant-admin",
        _ => defaultOwner,
    };

    private static string ResolveReviewOwner(RecoveryOperationFamily family, string reasonCode, string defaultOwner) => reasonCode switch
    {
        ChatBotMessageCodes.ConsentBasisMissing => "compliance-admin",
        "authenticity_review_required" or "mailbox_authenticity_anomaly" or "delegated_sender_ambiguous" => "mailbox-admin",
        _ => defaultOwner,
    };

    private static string ResolveTerminalOwner(RecoveryOperationFamily family, string reasonCode, string defaultOwner) => reasonCode switch
    {
        ChatBotMessageCodes.GraphPermissionRevoked or ChatBotMessageCodes.GraphPermissionDrift or "graph_scope_mismatch" or "tenant_missing" or "tenant_mismatch" => "tenant-admin",
        ChatBotMessageCodes.MailboxScopeMismatch or "mailbox_message_scope_mismatch" or ChatBotMessageCodes.MailboxSourceDisabled or "mailbox_source_inactive" or "mailbox_source_degraded" or "mailbox_source_activation_blocked" or "authenticity_blocked" or "authenticity_rejected" or ChatBotMessageCodes.AuthenticityStrictnessInvalid => "mailbox-admin",
        ChatBotMessageCodes.A6ContractUnapproved => "compliance-admin",
        _ => defaultOwner,
    };
}
