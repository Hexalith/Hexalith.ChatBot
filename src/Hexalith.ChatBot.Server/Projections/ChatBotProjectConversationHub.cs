using System.Security.Claims;

using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Authentication;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>
/// ChatBot-owned, metadata-only SignalR hub (Story 10.6b transport): broadcasts an advisory "project-conversation
/// changed" signal to a tenant group so subscribed UI clients re-query the typed read state. The project-conversation
/// signal carries only the tenant id, and mailbox association invalidations use the bounded FrontComposer detail shape
/// in a separate authenticated tenant group. Neither signal is authoritative or carries domain content. Colocated with
/// the in-process ChatBot read model (unlike the
/// cross-host EventStore relay, which the real topology cannot wire), so it is directly verifiable in one host.
/// </summary>
/// <remarks>
/// Each hub method names the ChatBot boundary policy that the endpoint's <c>RequireAuthorization</c> already applies
/// to the connection. Since .NET 11, SignalR authorizes an invocation from all of the method's own attributes, and
/// when none of them is authorization data it applies the host fallback policy. An <c>async</c> method always carries
/// the compiler's state-machine attribute, and the EventStore SDK's fallback denies every unclassified endpoint, so
/// without its own attribute every <see cref="JoinTenant"/> call would be refused before the tenant check runs.
/// Hub-class attributes guard only the connection, not the invocations.
/// </remarks>
internal sealed class ChatBotProjectConversationHub(IConfiguration configuration) : Hub
{
    private readonly IConfiguration _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));

    /// <summary>The hub endpoint path mapped by the ChatBot server host.</summary>
    public const string HubPath = MailboxAssociationProjectionChange.HubPath;

    /// <summary>The client-facing broadcast method name.</summary>
    public const string ProjectConversationChangedClientMethod = "ProjectConversationChanged";

    /// <summary>The SignalR group name for a tenant's project-conversation change signals.</summary>
    public static string GroupFor(string tenantId)
    {
        if (!IsMailboxAssociationTenant(tenantId))
        {
            throw new ArgumentException("Tenant identifiers for SignalR groups must be bounded safe segments.", nameof(tenantId));
        }

        return $"project-conversation:{tenantId}";
    }

    /// <summary>Returns the group name for bounded FrontComposer project-conversation projection invalidations.</summary>
    internal static string ProjectConversationDetailGroupFor(string tenantId)
    {
        if (!IsMailboxAssociationTenant(tenantId))
        {
            throw new ArgumentException("Tenant identifiers for SignalR groups must be bounded safe segments.", nameof(tenantId));
        }

        return $"{ProjectConversationProjectionChange.ProjectionType}:detail:{tenantId}";
    }

    /// <summary>Returns the group name for the mailbox association projection in one trusted tenant.</summary>
    internal static string MailboxAssociationGroupFor(string tenantId)
    {
        if (!IsMailboxAssociationTenant(tenantId))
        {
            throw new ArgumentException("Tenant identifiers for SignalR groups must be bounded safe segments.", nameof(tenantId));
        }

        return $"{MailboxAssociationProjectionChange.ProjectionType}:{tenantId}";
    }

    /// <summary>Checks that a tenant fits the bounded, unambiguous SignalR group segment.</summary>
    internal static bool IsMailboxAssociationTenant(string? tenantId)
        => tenantId is { Length: > 0 and <= 64 }
            && !string.IsNullOrWhiteSpace(tenantId)
            && !char.IsWhiteSpace(tenantId[0])
            && !char.IsWhiteSpace(tenantId[^1])
            && !tenantId.Any(static character => character is ':' or '%' or '/' or '\\' || char.IsControl(character));

    /// <summary>
    /// Joins the caller to the tenant's project-conversation change group. Fails closed on a malformed tenant, on a
    /// cross-tenant join when the caller is authenticated, and on ANY join from an unauthenticated caller when JWT
    /// bearer auth is configured (the deployment security posture). An unauthenticated caller is allowed only in the
    /// no-JWT dev/test posture, mirroring the rest of the self-hosted topology.
    /// </summary>
    [Authorize(Policy = ChatBotApplicationBoundaryPolicy.Name)]
    public async Task JoinTenant(string tenantId)
    {
        if (!IsMailboxAssociationTenant(tenantId))
        {
            throw new HubException("invalid-tenant");
        }

        if (!IsTenantAuthorized(tenantId))
        {
            throw new HubException("tenant-forbidden");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(tenantId)).ConfigureAwait(false);
    }

    /// <summary>Leaves the caller from the tenant's project-conversation change group.</summary>
    [Authorize(Policy = ChatBotApplicationBoundaryPolicy.Name)]
    public Task LeaveTenant(string tenantId)
    {
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            return Task.CompletedTask;
        }

        if (!IsMailboxAssociationTenant(tenantId))
        {
            throw new HubException("invalid-tenant");
        }

        if (!IsTenantAuthorized(tenantId))
        {
            throw new HubException("tenant-forbidden");
        }

        return Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupFor(tenantId));
    }

    /// <summary>Joins the tenant-wide FrontComposer group for supported projection invalidations.</summary>
    [Authorize(Policy = ChatBotApplicationBoundaryPolicy.Name)]
    public Task JoinGroup(string projectionType, string tenantId)
    {
        string group = RequireAuthorizedProjectionGroup(projectionType, tenantId);
        return Groups.AddToGroupAsync(Context.ConnectionId, group);
    }

    /// <summary>Leaves the tenant-wide FrontComposer group for supported projection invalidations.</summary>
    [Authorize(Policy = ChatBotApplicationBoundaryPolicy.Name)]
    public Task LeaveGroup(string projectionType, string tenantId)
    {
        string group = RequireAuthorizedProjectionGroup(projectionType, tenantId);
        return Groups.RemoveFromGroupAsync(Context.ConnectionId, group);
    }

    private string RequireAuthorizedProjectionGroup(string projectionType, string tenantId)
    {
        bool supportedProjection = string.Equals(projectionType, MailboxAssociationProjectionChange.ProjectionType, StringComparison.Ordinal)
            || string.Equals(projectionType, ProjectConversationProjectionChange.ProjectionType, StringComparison.Ordinal);
        if (!supportedProjection
            || !IsMailboxAssociationTenant(tenantId)
            || Context.User is not { } principal
            || !ChatBotRequestContextResolver.TryResolve(principal, Contracts.Enums.ChatBotSurfaceOrigin.Ui, out ChatBotRequestContext? context, out _)
            || context is not { IsMachine: false }
            || !string.Equals(context.TenantId, tenantId, StringComparison.Ordinal))
        {
            throw new HubException("tenant-forbidden");
        }

        return string.Equals(projectionType, ProjectConversationProjectionChange.ProjectionType, StringComparison.Ordinal)
            ? ProjectConversationDetailGroupFor(tenantId)
            : MailboxAssociationGroupFor(tenantId);
    }

    private bool IsTenantAuthorized(string tenantId)
    {
        ClaimsPrincipal? user = Context.User;
        if (user?.Identities.Any(static identity => identity.IsAuthenticated) == true)
        {
            return ChatBotRequestContextResolver.TryResolve(user, Contracts.Enums.ChatBotSurfaceOrigin.Ui, out ChatBotRequestContext? context, out _) &&
                string.Equals(context?.TenantId, tenantId, StringComparison.Ordinal);
        }

        // Unauthenticated caller: allowed ONLY when JWT bearer auth is NOT configured — the in-process / self-hosted
        // dev & test posture, mirroring how Program.cs gates UseAuthentication on ChatBotJwtAuthentication.IsConfigured.
        // In a JWT-on deployment this fails CLOSED (an anonymous connection cannot join any tenant group): the host's
        // UseAuthentication only populates the principal from a present token, it never rejects an anonymous request,
        // so an unconditional allow-through would otherwise let an anonymous WebSocket join an arbitrary tenant group.
        return !ChatBotJwtAuthentication.IsConfigured(_configuration);
    }
}
