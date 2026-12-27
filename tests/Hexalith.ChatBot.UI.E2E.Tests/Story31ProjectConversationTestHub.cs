using System.Threading.Channels;

using Hexalith.ChatBot.Contracts.Queries;

using Microsoft.AspNetCore.SignalR;

namespace Hexalith.ChatBot.UI.E2E.Tests;

/// <summary>
/// Loopback SignalR test hub for Story 3.1 live-browser projection-nudge verification. Mirrors the
/// production <c>JoinTenant</c> and <c>JoinGroup</c> contract on <c>/hubs/chatbot/project-conversation-changes</c>.
/// </summary>
internal sealed class Story31ProjectConversationTestHub(Channel<string> joinedDetailGroups) : Hub
{
    public const string Tenant = "tenant-alpha";

    public Task JoinTenant(string tenantId)
        => Groups.AddToGroupAsync(Context.ConnectionId, $"project-conversation:{tenantId}");

    public async Task JoinGroup(string projectionType, string tenantId)
    {
        if (!string.Equals(projectionType, ProjectConversationProjectionChange.ProjectionType, StringComparison.Ordinal))
        {
            return;
        }

        string group = $"{projectionType}:detail:{tenantId}";
        await Groups.AddToGroupAsync(Context.ConnectionId, group).ConfigureAwait(false);
        _ = joinedDetailGroups.Writer.TryWrite(group);
    }
}
