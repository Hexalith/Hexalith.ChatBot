namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>Wire names for bounded, metadata-only project-conversation projection invalidations.</summary>
public static class ProjectConversationProjectionChange
{
    /// <summary>The tenant-grouped projection type.</summary>
    public const string ProjectionType = "project-conversation";

    /// <summary>The FrontComposer projection-change detail broadcast method.</summary>
    public const string DetailMethod = "ProjectionChangedDetail";

    /// <summary>The ChatBot server projection-change hub path.</summary>
    public const string HubPath = "/hubs/chatbot/project-conversation-changes";
}
