using System.Collections.Concurrent;

namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// Thread-safe in-memory implementation of <see cref="IMailboxIntakeAttemptTracker"/> partitioned strictly by
/// <c>(tenantId, mailboxId, providerMessageId)</c>.
/// </summary>
public sealed class InMemoryMailboxIntakeAttemptTracker : IMailboxIntakeAttemptTracker
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, (string Owner, DateTimeOffset ExpiresAtUtc)> _leases = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _retryCounts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _capturedIntakes = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public bool TryAcquireLease(
        string tenantId,
        string mailboxId,
        string providerMessageId,
        string leaseOwner,
        DateTimeOffset nowUtc,
        TimeSpan leaseDuration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(mailboxId);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerMessageId);
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseOwner);

        string key = PartitionKey(tenantId, mailboxId, providerMessageId);
        lock (_sync)
        {
            if (_leases.TryGetValue(key, out (string Owner, DateTimeOffset ExpiresAtUtc) existing) &&
                existing.ExpiresAtUtc > nowUtc &&
                !string.Equals(existing.Owner, leaseOwner, StringComparison.Ordinal))
            {
                return false;
            }

            _leases[key] = (leaseOwner, nowUtc.ToUniversalTime().Add(leaseDuration));
            return true;
        }
    }

    /// <inheritdoc />
    public void ReleaseLease(string tenantId, string mailboxId, string providerMessageId, string leaseOwner)
    {
        string key = PartitionKey(tenantId, mailboxId, providerMessageId);
        lock (_sync)
        {
            if (_leases.TryGetValue(key, out (string Owner, DateTimeOffset ExpiresAtUtc) existing) &&
                string.Equals(existing.Owner, leaseOwner, StringComparison.Ordinal))
            {
                _leases.Remove(key);
            }
        }
    }

    /// <inheritdoc />
    public bool IsLeaseValid(string tenantId, string mailboxId, string providerMessageId, string leaseOwner, DateTimeOffset nowUtc)
    {
        string key = PartitionKey(tenantId, mailboxId, providerMessageId);
        lock (_sync)
        {
            return _leases.TryGetValue(key, out (string Owner, DateTimeOffset ExpiresAtUtc) existing) &&
                string.Equals(existing.Owner, leaseOwner, StringComparison.Ordinal) &&
                existing.ExpiresAtUtc > nowUtc.ToUniversalTime();
        }
    }

    /// <inheritdoc />
    public int GetRetryCount(string tenantId, string mailboxId, string providerMessageId)
        => _retryCounts.GetValueOrDefault(PartitionKey(tenantId, mailboxId, providerMessageId), 0);

    /// <inheritdoc />
    public int RecordRetryAttempt(string tenantId, string mailboxId, string providerMessageId)
        => _retryCounts.AddOrUpdate(PartitionKey(tenantId, mailboxId, providerMessageId), 1, static (_, current) => current + 1);

    /// <inheritdoc />
    public void RecordCapturedIntake(string tenantId, string mailboxId, string providerMessageId, string intakeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(intakeId);
        _capturedIntakes.TryAdd(PartitionKey(tenantId, mailboxId, providerMessageId), intakeId);
    }

    /// <inheritdoc />
    public string? TryGetCapturedIntake(string tenantId, string mailboxId, string providerMessageId)
        => _capturedIntakes.TryGetValue(PartitionKey(tenantId, mailboxId, providerMessageId), out string? intakeId)
            ? intakeId
            : null;

    private static string PartitionKey(string tenantId, string mailboxId, string providerMessageId)
        => $"tenant:{Uri.EscapeDataString(tenantId)}:mailbox:{Uri.EscapeDataString(mailboxId)}:msg:{Uri.EscapeDataString(providerMessageId)}";
}
