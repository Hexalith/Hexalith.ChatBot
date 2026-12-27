namespace Hexalith.ChatBot.UI.State.ProjectConversation;

public sealed record ProjectConversationLoadedAction(
    ProjectConversationModel Conversation,
    string? RequestId = null,
    string? RequestedProjectId = null,
    string? Cursor = null)
{
    /// <summary>When <see langword="true"/>, newly arrived items are staged without shifting scroll or focus while reading history.</summary>
    public bool PreserveReadingPosition { get; init; }
}
