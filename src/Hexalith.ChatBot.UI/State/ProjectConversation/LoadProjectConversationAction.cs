namespace Hexalith.ChatBot.UI.State.ProjectConversation;

public sealed record LoadProjectConversationAction(string ProjectId, string? Cursor = null)
{
    public string RequestId { get; init; } = Guid.NewGuid().ToString("N");

    public bool IsHistory => !string.IsNullOrWhiteSpace(Cursor);

    /// <summary>When <see langword="true"/>, new items returned by a background refresh are staged behind a keyboard-reachable new-updates action instead of shifting the reader's position.</summary>
    public bool PreserveReadingPosition { get; init; }
}
