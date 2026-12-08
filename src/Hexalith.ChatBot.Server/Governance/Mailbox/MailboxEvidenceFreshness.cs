namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Per-source freshness snapshot covering mailbox membership, delegation, provider permission, and tenant lifecycle.
/// </summary>
/// <param name="Membership">Currentness of mailbox membership evidence.</param>
/// <param name="Delegation">Currentness of mailbox delegation evidence.</param>
/// <param name="ProviderPermission">Currentness of least-privilege provider permission evidence.</param>
/// <param name="TenantLifecycle">Currentness of tenant lifecycle/active-state evidence.</param>
/// <param name="ObservedAtUtc">Optional UTC timestamp when this freshness snapshot was observed.</param>
/// <param name="MaxAge">Optional maximum freshness age; defaults to 5 minutes per AD-3.</param>
public sealed record MailboxEvidenceFreshness(
    MailboxEvidenceFreshnessState Membership,
    MailboxEvidenceFreshnessState Delegation,
    MailboxEvidenceFreshnessState ProviderPermission,
    MailboxEvidenceFreshnessState TenantLifecycle,
    DateTimeOffset? ObservedAtUtc = null,
    TimeSpan? MaxAge = null);
