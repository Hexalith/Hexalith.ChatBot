using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Pure fail-closed evaluator for governed mailbox source activation, enforcing exact-candidate A6 and A13
/// <c>approved-current</c> gate status with a single matching AD-12 <c>gate_set_id</c>, isolated per-source
/// evidence freshness, and strict no-<c>@</c> metadata sanitization.
/// </summary>
internal sealed class MailboxSourceActivationEvaluator(ISystemClock clock)
{
    private const string RedactedToken = "redacted";
    private static readonly TimeSpan DefaultMaxFreshnessAge = TimeSpan.FromMinutes(5);

    /// <summary>Evaluates one mailbox source independently without consulting or mutating sibling sources.</summary>
    /// <param name="evidence">The activation evidence for a single governed mailbox source.</param>
    /// <returns>A sanitized, fail-closed <see cref="MailboxSourceActivationDecision"/>.</returns>
    public MailboxSourceActivationDecision Evaluate(MailboxSourceActivationEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        DateTimeOffset nowUtc = clock.UtcNow;

        string? safeTenant = SanitizeNoAtToken(evidence.TenantId);
        string? safeMailbox = SanitizeNoAtToken(evidence.MailboxId);
        string? safePattern = SanitizeNoAtToken(evidence.MailboxPatternRef);
        string? safePolicySnapshot = SanitizeNoAtToken(evidence.PolicySnapshotId);
        string? safeCorrelation = SanitizeNoAtToken(evidence.CorrelationId);
        string? safeCandidate = SanitizeNoAtToken(evidence.CandidateRevision);

        string tenantOut = safeTenant ?? RedactedToken;
        string mailboxOut = safeMailbox ?? RedactedToken;
        string patternOut = safePattern ?? RedactedToken;

        if (safeTenant is null || safeMailbox is null || safePattern is null)
        {
            return Blocked(
                tenantOut,
                mailboxOut,
                patternOut,
                "mailbox_scope_invalid",
                "mailbox-admin",
                "provide_safe_mailbox_scope_identifiers",
                null,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        if (safeCandidate is null || !IsGateApprovedCurrent(evidence.A6Gate, "A6", safeCandidate, nowUtc))
        {
            return Blocked(
                tenantOut,
                mailboxOut,
                patternOut,
                "a6_gate_unaccepted",
                "compliance-admin",
                "obtain_a6_gate_acceptance",
                null,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        if (!IsGateApprovedCurrent(evidence.A13Gate, "A13", safeCandidate, nowUtc))
        {
            return Blocked(
                tenantOut,
                mailboxOut,
                patternOut,
                "a13_gate_unaccepted",
                "release-governance",
                "obtain_a13_gate_acceptance",
                null,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        // AD-12: Release Governance publishes one immutable gate_set_id binding every required gate for the candidate.
        if (!string.Equals(evidence.A6Gate!.GateSetId, evidence.A13Gate!.GateSetId, StringComparison.Ordinal))
        {
            return Blocked(
                tenantOut,
                mailboxOut,
                patternOut,
                "gate_set_mismatch",
                "release-governance",
                "align_release_gate_set",
                null,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        string sharedGateSetId = evidence.A6Gate.GateSetId!;

        if (!evidence.IsConfiguredEnabled)
        {
            return new MailboxSourceActivationDecision(
                tenantOut,
                mailboxOut,
                patternOut,
                MailboxSourceActivationState.Inactive,
                "mailbox_source_inactive",
                "mailbox-admin",
                "enable_governed_mailbox_source",
                CanActivateProduction: false,
                CanPersistTenantMaterial: false,
                CanClaimReadiness: false,
                sharedGateSetId,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        if (evidence.Freshness is null)
        {
            return Degraded(
                tenantOut,
                mailboxOut,
                patternOut,
                "mailbox_evidence_missing",
                "mailbox-admin",
                "refresh_mailbox_evidence",
                sharedGateSetId,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        MailboxEvidenceFreshness freshness = evidence.Freshness;
        if (freshness.MaxAge is { } configuredMaxAge &&
            (configuredMaxAge <= TimeSpan.Zero || configuredMaxAge > DefaultMaxFreshnessAge))
        {
            return Degraded(
                tenantOut,
                mailboxOut,
                patternOut,
                "mailbox_evidence_stale",
                "mailbox-admin",
                "refresh_mailbox_evidence",
                sharedGateSetId,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        TimeSpan maxAge = freshness.MaxAge ?? DefaultMaxFreshnessAge;
        if (freshness.ObservedAtUtc is not { } observedAt ||
            observedAt.Offset != TimeSpan.Zero ||
            observedAt > nowUtc ||
            nowUtc - observedAt >= maxAge)
        {
            return Degraded(
                tenantOut,
                mailboxOut,
                patternOut,
                "mailbox_evidence_stale",
                "mailbox-admin",
                "refresh_mailbox_evidence",
                sharedGateSetId,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        if (freshness.TenantLifecycle != MailboxEvidenceFreshnessState.Current)
        {
            return Degraded(
                tenantOut,
                mailboxOut,
                patternOut,
                "tenant_lifecycle_degraded",
                "tenant-admin",
                "verify_tenant_lifecycle_state",
                sharedGateSetId,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        if (freshness.ProviderPermission != MailboxEvidenceFreshnessState.Current)
        {
            return Degraded(
                tenantOut,
                mailboxOut,
                patternOut,
                "mailbox_provider_permission_degraded",
                "mailbox-admin",
                "refresh_provider_permission_evidence",
                sharedGateSetId,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        if (freshness.Membership != MailboxEvidenceFreshnessState.Current)
        {
            return Degraded(
                tenantOut,
                mailboxOut,
                patternOut,
                "mailbox_membership_degraded",
                "mailbox-admin",
                "refresh_mailbox_membership_evidence",
                sharedGateSetId,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        if (freshness.Delegation != MailboxEvidenceFreshnessState.Current)
        {
            return Degraded(
                tenantOut,
                mailboxOut,
                patternOut,
                "mailbox_delegation_degraded",
                "mailbox-admin",
                "refresh_mailbox_delegation_evidence",
                sharedGateSetId,
                safePolicySnapshot,
                safeCorrelation,
                nowUtc);
        }

        return new MailboxSourceActivationDecision(
            tenantOut,
            mailboxOut,
            patternOut,
            MailboxSourceActivationState.Active,
            "mailbox_source_active",
            "mailbox-admin",
            "none",
            CanActivateProduction: true,
            CanPersistTenantMaterial: true,
            CanClaimReadiness: true,
            sharedGateSetId,
            safePolicySnapshot,
            safeCorrelation,
            nowUtc);
    }

    /// <summary>Evaluates a batch of mailbox sources independently so degradation on one never contaminates siblings.</summary>
    /// <param name="sources">The per-source activation inputs.</param>
    /// <returns>The independent per-source activation decisions in input order.</returns>
    public IReadOnlyList<MailboxSourceActivationDecision> EvaluateAll(IEnumerable<MailboxSourceActivationEvidence> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return sources.Select(Evaluate).ToArray();
    }

    /// <summary>Sanitizes a metadata token while strictly rejecting raw <c>@</c> PII and wildcard <c>*</c> values.</summary>
    /// <param name="value">The candidate metadata token.</param>
    /// <returns>The validated token, or <see langword="null"/> when absent or unsafe.</returns>
    internal static string? SanitizeNoAtToken(string? value)
        => AuditMetadata.SafeOptionalToken(value) is { } safe &&
            !safe.Contains('@', StringComparison.Ordinal) &&
            !string.Equals(safe, "*", StringComparison.Ordinal)
            ? safe
            : null;

    private static bool IsGateApprovedCurrent(
        GovernanceGateEvidence? gate,
        string expectedGateId,
        string expectedCandidateRevision,
        DateTimeOffset nowUtc)
        => gate is not null &&
            string.Equals(gate.GateId, expectedGateId, StringComparison.Ordinal) &&
            gate.Status == GovernanceGateStatus.ApprovedCurrent &&
            !gate.IsSyntheticOrMetadataOnly &&
            SanitizeNoAtToken(gate.GateSetId) is not null &&
            string.Equals(gate.CandidateRevision, expectedCandidateRevision, StringComparison.Ordinal) &&
            gate.ExpiresAtUtc is { } expiresAt &&
            expiresAt.Offset == TimeSpan.Zero &&
            expiresAt > nowUtc &&
            (gate.EvidenceDigest is null || SanitizeNoAtToken(gate.EvidenceDigest) is not null);

    private static MailboxSourceActivationDecision Blocked(
        string tenantId,
        string mailboxId,
        string patternRef,
        string reasonCode,
        string ownerRole,
        string nextSafeAction,
        string? gateSetId,
        string? policySnapshotId,
        string? correlationId,
        DateTimeOffset evaluatedAtUtc)
        => new(
            tenantId,
            mailboxId,
            patternRef,
            MailboxSourceActivationState.Blocked,
            reasonCode,
            ownerRole,
            nextSafeAction,
            CanActivateProduction: false,
            CanPersistTenantMaterial: false,
            CanClaimReadiness: false,
            gateSetId,
            policySnapshotId,
            correlationId,
            evaluatedAtUtc);

    private static MailboxSourceActivationDecision Degraded(
        string tenantId,
        string mailboxId,
        string patternRef,
        string reasonCode,
        string ownerRole,
        string nextSafeAction,
        string gateSetId,
        string? policySnapshotId,
        string? correlationId,
        DateTimeOffset evaluatedAtUtc)
        => new(
            tenantId,
            mailboxId,
            patternRef,
            MailboxSourceActivationState.Degraded,
            reasonCode,
            ownerRole,
            nextSafeAction,
            CanActivateProduction: false,
            CanPersistTenantMaterial: false,
            CanClaimReadiness: false,
            gateSetId,
            policySnapshotId,
            correlationId,
            evaluatedAtUtc);
}
