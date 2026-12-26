using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Recovery;

/// <summary>
/// Declarative specification of a versioned Retry Profile row from <c>addendum.md</c> §Retry Profiles.
/// </summary>
/// <param name="Family">The workflow family governed by this profile.</param>
/// <param name="Version">Version token recorded in retry audit envelopes (e.g. <c>retry-profile.v1</c>).</param>
/// <param name="MaxAutomaticRetries">Maximum automatic retries excluding the initial attempt.</param>
/// <param name="InitialBackoff">Initial exponential backoff base delay.</param>
/// <param name="MaxBackoff">Maximum backoff cap.</param>
/// <param name="ActivityLeaseDuration">Bounded lease duration for worker execution.</param>
/// <param name="ExhaustionState">Classification state entered upon retry exhaustion.</param>
/// <param name="OwnerRole">Accountable owner role on exhaustion or manual recovery.</param>
/// <param name="ManualRecoveryCommand">Named manual recovery or successor command.</param>
/// <param name="RetryableReasonCodes">Closed set of retryable reason codes.</param>
/// <param name="AlwaysTerminalReasonCodes">Closed set of always-terminal (no blind retry) reason codes.</param>
/// <param name="QuarantineReasonCodes">Closed set of reason codes routed to quarantine/dead-letter.</param>
/// <param name="ReviewReasonCodes">Closed set of reason codes routed to human review.</param>
/// <param name="SkippedReasonCodes">Closed set of finite reason codes routed to terminal <c>Skipped</c>.</param>
public sealed record RetryProfileSpecification(
    RecoveryOperationFamily Family,
    string Version,
    int MaxAutomaticRetries,
    TimeSpan InitialBackoff,
    TimeSpan MaxBackoff,
    TimeSpan ActivityLeaseDuration,
    RecoveryFailureClassificationState ExhaustionState,
    string OwnerRole,
    string ManualRecoveryCommand,
    IReadOnlySet<string> RetryableReasonCodes,
    IReadOnlySet<string> AlwaysTerminalReasonCodes,
    IReadOnlySet<string> QuarantineReasonCodes,
    IReadOnlySet<string> ReviewReasonCodes,
    IReadOnlySet<string> SkippedReasonCodes)
{
    /// <summary>Total attempts allowed including the initial attempt.</summary>
    public int MaxTotalAttempts => MaxAutomaticRetries + 1;
}
