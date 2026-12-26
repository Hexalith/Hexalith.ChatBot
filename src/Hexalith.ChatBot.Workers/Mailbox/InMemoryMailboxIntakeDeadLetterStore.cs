using System.Collections.Concurrent;

namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// Thread-safe in-memory implementation of <see cref="IMailboxIntakeDeadLetterStore"/> isolated by
/// <c>(tenantId, mailboxId, providerMessageId)</c>.
/// </summary>
public sealed class InMemoryMailboxIntakeDeadLetterStore : IMailboxIntakeDeadLetterStore
{
    private readonly ConcurrentDictionary<string, MailboxIntakeDeadLetterEntry> _entries = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public void Record(MailboxIntakeDeadLetterEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.TenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.MailboxId);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.ProviderMessageId);

        _entries[PartitionKey(entry.TenantId, entry.MailboxId, entry.ProviderMessageId)] = entry;
    }

    /// <inheritdoc />
    public MailboxIntakeDeadLetterEntry? Get(string tenantId, string mailboxId, string providerMessageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(mailboxId);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerMessageId);

        return _entries.TryGetValue(PartitionKey(tenantId, mailboxId, providerMessageId), out MailboxIntakeDeadLetterEntry? entry)
            && string.Equals(entry.TenantId, tenantId, StringComparison.Ordinal)
            ? entry
            : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<MailboxIntakeDeadLetterEntry> ListForTenant(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return _entries.Values
            .Where(entry => string.Equals(entry.TenantId, tenantId, StringComparison.Ordinal))
            .OrderBy(static entry => entry.RecordedAtUtc)
            .ThenBy(static entry => entry.MailboxId, StringComparer.Ordinal)
            .ThenBy(static entry => entry.ProviderMessageId, StringComparer.Ordinal)
            .ToArray();
    }

    private static string PartitionKey(string tenantId, string mailboxId, string providerMessageId)
        => $"tenant:{Uri.EscapeDataString(tenantId)}:mailbox:{Uri.EscapeDataString(mailboxId)}:msg:{Uri.EscapeDataString(providerMessageId)}";
}
