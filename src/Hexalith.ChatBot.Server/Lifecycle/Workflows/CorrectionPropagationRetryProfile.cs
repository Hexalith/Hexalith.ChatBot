using System.Security.Cryptography;
using System.Text;

using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>
/// Approved Retry Profile v1 (and validated stricter deployment/tenant overrides) for correction propagation.
/// Automatic retries exclude the initial attempt, backoff uses deterministic exponential full jitter so Dapr
/// workflow replay remains reproducible, and always-terminal reasons never blind-retry.
/// </summary>
internal sealed record CorrectionPropagationRetryProfile(
    string Version,
    int MaxAutomaticRetries,
    TimeSpan InitialBackoff,
    TimeSpan MaxBackoff,
    TimeSpan ActivityLeaseDuration,
    IReadOnlySet<string> AdditionalTerminalReasons)
{
    /// <summary>The approved baseline Retry Profile v1 identifier recorded in audit and status metadata.</summary>
    public const string VersionV1 = "retry-profile.v1";

    /// <summary>Minimum deterministic jitter floor so timers remain strictly positive on replay.</summary>
    public static readonly TimeSpan MinJitterFloor = TimeSpan.FromMilliseconds(250);

    /// <summary>Approved baseline Retry Profile v1 defaults for correction propagation.</summary>
    public static CorrectionPropagationRetryProfile DefaultV1 { get; } = new(
        VersionV1,
        MaxAutomaticRetries: 4,
        InitialBackoff: TimeSpan.FromSeconds(2),
        MaxBackoff: TimeSpan.FromMinutes(2),
        ActivityLeaseDuration: TimeSpan.FromSeconds(30),
        AdditionalTerminalReasons: new HashSet<string>(StringComparer.Ordinal));

    /// <summary>Reasons that are always terminal under Retry Profile v1 and can never be made retryable.</summary>
    private static readonly HashSet<string> AlwaysTerminalReasons = new(StringComparer.Ordinal)
    {
        "authorization_denied",
        "invalid_correction_propagation_start",
        "invalid_correction_store_acknowledgement",
        "invalid_correction_propagation_delay",
        "tenant_isolation_violation",
        "manifest_integrity_violation",
        "owner_permanent_rejection",
        "memories_correction_failed",
        "memories_correction_invalid_status",
        "vector_reindex_failed",
        CorrectionPropagationWorkflowFailureCodes.PermanentFailure,
    };

    /// <summary>Transient reasons eligible for automatic retry under Retry Profile v1.</summary>
    private static readonly HashSet<string> BaselineRetryableReasons = new(StringComparer.Ordinal)
    {
        CorrectionPropagationWorkflowFailureCodes.StoreUnavailable,
        CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable,
        CorrectionPropagationWorkflowFailureCodes.AuditUnavailable,
        CorrectionPropagationWorkflowFailureCodes.WorkflowUnavailable,
        CorrectionPropagationWorkflowFailureCodes.Unconfirmed,
        CorrectionPropagationWorkflowFailureCodes.LeaseExpired,
        CorrectionPropagationWorkflowFailureCodes.SloExceeded,
        "dependency_degraded",
        "version_conflict",
        "memories_correction_timed_out",
    };

    /// <summary>Maximum total attempts including the initial attempt (1 + <see cref="MaxAutomaticRetries"/>).</summary>
    public int MaxTotalAttempts => 1 + MaxAutomaticRetries;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="reasonCode"/> is eligible for automatic retry
    /// under this profile. Unknown and always-terminal reasons fail closed to non-retryable.
    /// </summary>
    /// <param name="reasonCode">The typed failure reason code.</param>
    /// <returns><see langword="true"/> if retryable; otherwise <see langword="false"/>.</returns>
    public bool IsRetryable(string? reasonCode)
    {
        if (string.IsNullOrWhiteSpace(reasonCode))
        {
            return false;
        }

        if (AlwaysTerminalReasons.Contains(reasonCode) || AdditionalTerminalReasons.Contains(reasonCode))
        {
            return false;
        }

        return BaselineRetryableReasons.Contains(reasonCode);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="reasonCode"/> is explicitly classified as
    /// always-terminal under Retry Profile v1 or forced terminal by a stricter declared profile.
    /// </summary>
    /// <param name="reasonCode">The typed failure reason code.</param>
    /// <returns><see langword="true"/> if explicitly terminal; otherwise <see langword="false"/>.</returns>
    public bool IsExplicitlyTerminal(string? reasonCode)
        => !string.IsNullOrWhiteSpace(reasonCode) &&
            (AlwaysTerminalReasons.Contains(reasonCode) || AdditionalTerminalReasons.Contains(reasonCode));

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="reasonCode"/> is non-retryable under this profile
    /// (always-terminal, stricter-profile terminal, or unrecognized).
    /// </summary>
    /// <param name="reasonCode">The typed failure reason code.</param>
    /// <returns><see langword="true"/> if terminal; otherwise <see langword="false"/>.</returns>
    public bool IsTerminal(string? reasonCode) => !IsRetryable(reasonCode);

    /// <summary>
    /// Computes deterministic exponential full-jitter backoff uniformly distributed over
    /// [<see cref="MinJitterFloor"/>, cap] so Dapr workflow replays produce identical timers while distinct
    /// workflow instances spread wakeups across partitions.
    /// </summary>
    /// <param name="workflowInstanceId">Stable workflow instance identity used as the deterministic seed.</param>
    /// <param name="retryAttempt">One-based automatic retry attempt number.</param>
    /// <returns>The positive bounded backoff duration.</returns>
    public TimeSpan ComputeBackoff(string workflowInstanceId, int retryAttempt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workflowInstanceId);

        int exponent = Math.Clamp(retryAttempt - 1, 0, 10);
        double capMs = Math.Min(
            InitialBackoff.TotalMilliseconds * (1 << exponent),
            MaxBackoff.TotalMilliseconds);
        if (capMs <= MinJitterFloor.TotalMilliseconds)
        {
            return TimeSpan.FromMilliseconds(Math.Max(1, capMs));
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{Version}:{workflowInstanceId}:{retryAttempt}"));
        ulong sample = BitConverter.ToUInt64(hash, 0);
        double fraction = sample / (double)ulong.MaxValue;
        double jitteredMs = MinJitterFloor.TotalMilliseconds + (fraction * (capMs - MinJitterFloor.TotalMilliseconds));
        return TimeSpan.FromMilliseconds(Math.Clamp(jitteredMs, MinJitterFloor.TotalMilliseconds, MaxBackoff.TotalMilliseconds));
    }

    /// <summary>
    /// Builds and validates a profile equal to or strictly tighter than <see cref="DefaultV1"/>.
    /// Rejects any attempt to raise automatic retries, exceed v1 backoff caps, or use an unapproved version.
    /// </summary>
    /// <param name="version">Declared profile version identifier.</param>
    /// <param name="maxAutomaticRetries">Optional stricter automatic-retry ceiling.</param>
    /// <param name="initialBackoff">Optional initial backoff duration.</param>
    /// <param name="maxBackoff">Optional stricter maximum backoff cap.</param>
    /// <param name="activityLeaseDuration">Optional bounded activity lease duration.</param>
    /// <param name="additionalTerminalReasons">Optional extra reason codes forced terminal by a stricter profile.</param>
    /// <returns>A validated retry profile.</returns>
    public static CorrectionPropagationRetryProfile CreateValidated(
        string? version = null,
        int? maxAutomaticRetries = null,
        TimeSpan? initialBackoff = null,
        TimeSpan? maxBackoff = null,
        TimeSpan? activityLeaseDuration = null,
        IEnumerable<string>? additionalTerminalReasons = null)
    {
        string resolvedVersion = string.IsNullOrWhiteSpace(version) ? VersionV1 : version.Trim();
        bool validPrefix = string.Equals(resolvedVersion, VersionV1, StringComparison.Ordinal) ||
            (resolvedVersion.StartsWith($"{VersionV1}.", StringComparison.Ordinal) &&
                resolvedVersion.Length > VersionV1.Length + 1 &&
                !resolvedVersion.EndsWith('.'));
        if (!validPrefix || !AuditMetadata.IsSafeStableIdentifier(resolvedVersion))
        {
            throw new InvalidOperationException(
                $"Correction propagation retry profile '{resolvedVersion}' is not approved. "
                + $"Expected '{VersionV1}' or a stricter audit-safe '{VersionV1}.*' profile.");
        }

        int resolvedRetries = maxAutomaticRetries ?? DefaultV1.MaxAutomaticRetries;
        if (resolvedRetries < 0 || resolvedRetries > DefaultV1.MaxAutomaticRetries)
        {
            throw new InvalidOperationException(
                $"Correction propagation MaxAutomaticRetries ({resolvedRetries}) cannot exceed Retry Profile v1 ceiling ({DefaultV1.MaxAutomaticRetries}).");
        }

        TimeSpan resolvedMaxBackoff = maxBackoff ?? DefaultV1.MaxBackoff;
        if (resolvedMaxBackoff <= TimeSpan.Zero || resolvedMaxBackoff > DefaultV1.MaxBackoff)
        {
            throw new InvalidOperationException(
                $"Correction propagation MaxBackoff ({resolvedMaxBackoff}) must be positive and cannot exceed Retry Profile v1 cap ({DefaultV1.MaxBackoff}).");
        }

        TimeSpan resolvedInitialBackoff = initialBackoff ?? DefaultV1.InitialBackoff;
        if (resolvedInitialBackoff <= TimeSpan.Zero || resolvedInitialBackoff > resolvedMaxBackoff)
        {
            throw new InvalidOperationException(
                $"Correction propagation InitialBackoff ({resolvedInitialBackoff}) must be positive and cannot exceed MaxBackoff ({resolvedMaxBackoff}).");
        }

        TimeSpan resolvedLease = activityLeaseDuration ?? DefaultV1.ActivityLeaseDuration;
        if (resolvedLease < TimeSpan.FromMilliseconds(100) || resolvedLease > TimeSpan.FromMinutes(5))
        {
            throw new InvalidOperationException(
                $"Correction propagation ActivityLeaseDuration ({resolvedLease}) must be between 100ms and 5 minutes.");
        }

        HashSet<string> terminalOverrides = new(StringComparer.Ordinal);
        if (additionalTerminalReasons is not null)
        {
            foreach (string reason in additionalTerminalReasons)
            {
                if (!string.IsNullOrWhiteSpace(reason))
                {
                    _ = terminalOverrides.Add(reason.Trim());
                }
            }
        }

        return new CorrectionPropagationRetryProfile(
            resolvedVersion,
            resolvedRetries,
            resolvedInitialBackoff,
            resolvedMaxBackoff,
            resolvedLease,
            terminalOverrides);
    }
}
