using System.Threading.Channels;

using Hexalith.ChatBot.Contracts.Queries;

using Microsoft.AspNetCore.SignalR;

namespace Hexalith.ChatBot.UI.E2E.Tests;

/// <summary>Exposes the package's real SignalR subscription protocol to the Chromium UI fixture.</summary>
internal sealed class MailboxAssociationProjectionTestHub(Channel<HubCallerContext> joins) : Hub
{
    public const string Tenant = "tenant-alpha";

    public Task JoinTenant(string tenantId) => Groups.AddToGroupAsync(Context.ConnectionId, $"legacy:{tenantId}");

    public async Task JoinGroup(string projectionType, string tenantId)
    {
        if (projectionType != MailboxAssociationProjectionChange.ProjectionType || tenantId != Tenant)
        {
            throw new HubException("wrong test group");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, Tenant).ConfigureAwait(false);
        _ = joins.Writer.TryWrite(Context);
    }

    public Task LeaveGroup(string projectionType, string tenantId)
        => Groups.RemoveFromGroupAsync(Context.ConnectionId, Tenant);
}
