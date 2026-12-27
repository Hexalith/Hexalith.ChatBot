namespace Hexalith.ChatBot.UI.State.ProjectConversation;

/// <summary>Clears circuit-scoped private conversation state when the contributor leaves the S1 route.</summary>
/// <param name="ProjectId">The project identifier being left, if any.</param>
public sealed record LeaveProjectConversationAction(string? ProjectId = null);
