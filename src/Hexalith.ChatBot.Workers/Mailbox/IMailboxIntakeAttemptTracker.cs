namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// Tracks per-partition automatic retry attempt counts and bounded execution leases for mailbox intake
/// without allowing one tenant or mailbox partition to block or corrupt sibling partitions.
/// </summary>
public interface IMailboxIntakeAttemptTracker
{
    /// <summary>Attempts to acquire a bounded lease for one source message partition.</summary>
    /// <param name="tenantId">Tenant partition identifier.</param>
    /// <param name="mailboxId">Mailbox partition identifier.</param>
    /// <param name="providerMessageId">Provider message identifier.</param>
    /// <param name="leaseOwner">Unique worker lease owner token.</param>
    /// <param name="nowUtc">Current server UTC instant.</param>
    /// <param name="leaseDuration">Bounded lease duration.</param>
    /// <returns><see langword="true"/> when the lease was acquired (including after an expired prior lease); otherwise <see langword="false"/>.</returns>
    bool TryAcquireLease(
        string tenantId,
        string mailboxId,
        string providerMessageId,
        string leaseOwner,
        DateTimeOffset nowUtc,
        TimeSpan leaseDuration);

    /// <summary>Releases a held lease when owned by <paramref name="leaseOwner"/>.</summary>
    /// <param name="tenantId">Tenant partition identifier.</param>
    /// <param name="mailboxId">Mailbox partition identifier.</param>
    /// <param name="providerMessageId">Provider message identifier.</param>
    /// <param name="leaseOwner">Lease owner token.</param>
    void ReleaseLease(string tenantId, string mailboxId, string providerMessageId, string leaseOwner);

    /// <summary>Checks whether the lease is still valid at <paramref name="nowUtc"/>.</summary>
    /// <param name="tenantId">Tenant partition identifier.</param>
    /// <param name="mailboxId">Mailbox partition identifier.</param>
    /// <param name="providerMessageId">Provider message identifier.</param>
    /// <param name="leaseOwner">Lease owner token.</param>
    /// <param name="nowUtc">Current server UTC instant.</param>
    /// <returns><see langword="true"/> when the lease is active and not expired.</returns>
    bool IsLeaseValid(string tenantId, string mailboxId, string providerMessageId, string leaseOwner, DateTimeOffset nowUtc);

    /// <summary>Returns the number of automatic retries previously recorded for this partition.</summary>
    /// <param name="tenantId">Tenant partition identifier.</param>
    /// <param name="mailboxId">Mailbox partition identifier.</param>
    /// <param name="providerMessageId">Provider message identifier.</param>
    /// <returns>Zero-based prior automatic retry count.</returns>
    int GetRetryCount(string tenantId, string mailboxId, string providerMessageId);

    /// <summary>Records one failed retryable attempt and returns the incremented retry count.</summary>
    /// <param name="tenantId">Tenant partition identifier.</param>
    /// <param name="mailboxId">Mailbox partition identifier.</param>
    /// <param name="providerMessageId">Provider message identifier.</param>
    /// <returns>Updated automatic retry count.</returns>
    int RecordRetryAttempt(string tenantId, string mailboxId, string providerMessageId);

    /// <summary>Records the completed authoritative intake ULID for duplicate convergence.</summary>
    /// <param name="tenantId">Tenant partition identifier.</param>
    /// <param name="mailboxId">Mailbox partition identifier.</param>
    /// <param name="providerMessageId">Provider message identifier.</param>
    /// <param name="intakeId">Captured source intake ULID.</param>
    void RecordCapturedIntake(string tenantId, string mailboxId, string providerMessageId, string intakeId);

    /// <summary>Returns the previously captured authoritative intake ULID when already recorded.</summary>
    /// <param name="tenantId">Tenant partition identifier.</param>
    /// <param name="mailboxId">Mailbox partition identifier.</param>
    /// <param name="providerMessageId">Provider message identifier.</param>
    /// <returns>The existing intake ULID or <see langword="null"/>.</returns>
    string? TryGetCapturedIntake(string tenantId, string mailboxId, string providerMessageId);
}
