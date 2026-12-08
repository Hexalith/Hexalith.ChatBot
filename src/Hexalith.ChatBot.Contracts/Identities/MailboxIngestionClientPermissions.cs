namespace Hexalith.ChatBot.Contracts.Identities;

/// <summary>
/// Closed least-privilege permission vocabulary and lifetime bounds for the governed
/// <c>mailbox-ingestion-client</c> service-client class.
/// </summary>
public static class MailboxIngestionClientPermissions
{
    /// <summary>Permission to receive provider mailbox events for the bound mailbox pattern.</summary>
    public const string MailboxEventReceive = "MailboxEvent.Receive";

    /// <summary>Permission to submit metadata-only message intake capture for the bound mailbox pattern.</summary>
    public const string MessageCapture = "Message.Capture";

    /// <summary>Permission to capture attachment reference metadata for the bound mailbox pattern.</summary>
    public const string AttachmentCapture = "Attachment.Capture";

    /// <summary>Maximum governed lifetime (90 days) for a <c>mailbox-ingestion-client</c> grant.</summary>
    public static readonly TimeSpan MaxGrantLifetime = TimeSpan.FromDays(90);

    /// <summary>The exact closed permission set required for a governed <c>mailbox-ingestion-client</c> grant.</summary>
    public static IReadOnlyList<string> Required { get; } =
    [
        MailboxEventReceive,
        MessageCapture,
        AttachmentCapture,
    ];

    /// <summary>Determines whether a permission string is one of the three closed ingestion permissions (ordinal case-sensitive).</summary>
    /// <param name="permission">The candidate permission token.</param>
    /// <returns><see langword="true"/> when <paramref name="permission"/> matches a declared permission exactly.</returns>
    public static bool IsAllowed(string? permission)
        => permission is MailboxEventReceive or MessageCapture or AttachmentCapture;

    /// <summary>
    /// Determines whether <paramref name="permissions"/> is the exact, duplicate-free, case-sensitive set of all
    /// three required <c>mailbox-ingestion-client</c> permissions.
    /// </summary>
    /// <param name="permissions">The candidate permission collection.</param>
    /// <returns><see langword="true"/> only when all three required permissions are present with no extras or duplicates.</returns>
    public static bool IsExactRequiredSet(IReadOnlyList<string>? permissions)
    {
        if (permissions is null || permissions.Count != Required.Count)
        {
            return false;
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string permission in permissions)
        {
            if (!IsAllowed(permission) || !seen.Add(permission))
            {
                return false;
            }
        }

        return seen.Count == Required.Count;
    }
}
