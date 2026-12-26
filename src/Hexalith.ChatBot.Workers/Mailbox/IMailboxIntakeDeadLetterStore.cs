namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// Tenant-, mailbox-, and source-partitioned dead-letter and quarantine store for mailbox intake recovery.
/// </summary>
public interface IMailboxIntakeDeadLetterStore
{
    /// <summary>Records or updates a dead-letter entry inside its exact tenant/mailbox/source partition.</summary>
    /// <param name="entry">The metadata-only dead-letter entry.</param>
    void Record(MailboxIntakeDeadLetterEntry entry);

    /// <summary>Returns the dead-letter entry for an exact tenant, mailbox, and provider message identity.</summary>
    /// <param name="tenantId">Tenant partition identifier.</param>
    /// <param name="mailboxId">Mailbox partition identifier.</param>
    /// <param name="providerMessageId">Provider message identifier.</param>
    /// <returns>The entry if present in that exact partition; otherwise <see langword="null"/>.</returns>
    MailboxIntakeDeadLetterEntry? Get(string tenantId, string mailboxId, string providerMessageId);

    /// <summary>Lists all dead-letter entries isolated strictly to the specified tenant.</summary>
    /// <param name="tenantId">Tenant partition identifier.</param>
    /// <returns>Tenant-scoped entries only.</returns>
    IReadOnlyList<MailboxIntakeDeadLetterEntry> ListForTenant(string tenantId);
}
