namespace Hexalith.ChatBot.UI.State.ProjectConversation;

/// <summary>Applies staged authoritative conversation updates after the user activates the keyboard-reachable new-updates action.</summary>
/// <param name="ProjectId">The active project identifier whose pending updates should be applied.</param>
public sealed record ApplyPendingProjectConversationUpdatesAction(string ProjectId);
