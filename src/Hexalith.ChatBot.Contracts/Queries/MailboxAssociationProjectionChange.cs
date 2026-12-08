namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>Wire names for the advisory mailbox-association projection invalidation.</summary>
public static class MailboxAssociationProjectionChange
{
    /// <summary>The tenant-grouped projection type.</summary>
    public const string ProjectionType = "mailbox-association-context";

    /// <summary>The FrontComposer projection-change detail broadcast method.</summary>
    public const string DetailMethod = "ProjectionChangedDetail";

    /// <summary>The ChatBot server projection-change hub path.</summary>
    public const string HubPath = "/hubs/chatbot/project-conversation-changes";
}
