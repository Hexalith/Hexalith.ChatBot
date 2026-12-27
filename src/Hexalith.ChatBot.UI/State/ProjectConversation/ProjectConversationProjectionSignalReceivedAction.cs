namespace Hexalith.ChatBot.UI.State.ProjectConversation;

// Raised by the workspace when the advisory tenant-scoped SignalR transport reports a
// project-conversation projection change for the current tenant. Carries no trusted payload/content; the
// effect always re-queries authoritative server state. ProjectId/TenantId let the effect fail closed on a signal
// that does not match the loaded conversation.
public sealed record ProjectConversationProjectionSignalReceivedAction(string ProjectId, string TenantId)
{
    public long ScopeVersion { get; init; }

    /// <summary>When <see langword="true"/>, the reader is viewing older content and incoming items should be staged behind a new-updates action.</summary>
    public bool PreserveReadingPosition { get; init; }
}
