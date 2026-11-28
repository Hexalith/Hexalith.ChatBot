using Hexalith.ChatBot.Server.Gateway;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Refuses every command type, so a test reaches the spine allowlist denial after authorization.</summary>
internal sealed class DenyingSpineCommandAllowlist : ISpineCommandAllowlist
{
    /// <inheritdoc />
    public bool IsAllowed(string? commandType) => false;
}
