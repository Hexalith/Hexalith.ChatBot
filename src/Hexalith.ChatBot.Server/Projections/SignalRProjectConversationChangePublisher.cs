using System.Globalization;

using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;

using Microsoft.AspNetCore.SignalR;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>
/// Broadcasts advisory "project-conversation changed" signals over the ChatBot-owned
/// <see cref="ChatBotProjectConversationHub"/> to the tenant group. Metadata-only (tenant id and bounded
/// <c>ProjectionChangedDetail</c> metadata only); the UI always re-queries authoritative server state on receipt.
/// </summary>
internal sealed class SignalRProjectConversationChangePublisher(IHubContext<ChatBotProjectConversationHub> hubContext)
    : IProjectConversationChangePublisher
{
    private readonly IHubContext<ChatBotProjectConversationHub> _hubContext = hubContext ?? throw new ArgumentNullException(nameof(hubContext));

    /// <inheritdoc/>
    public async Task PublishProjectConversationChangedAsync(string tenantId, CancellationToken cancellationToken = default)
    {
        if (!ChatBotProjectConversationHub.IsMailboxAssociationTenant(tenantId))
        {
            return;
        }

        // Advisory + fail-open: a broadcast failure (no clients, transport hiccup) must never break projection
        // application. Clients still converge via their typed re-query / fallback.
        try
        {
            await _hubContext.Clients
                .Group(ChatBotProjectConversationHub.GroupFor(tenantId))
                .SendAsync(ChatBotProjectConversationHub.ProjectConversationChangedClientMethod, tenantId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort advisory signal; swallow.
        }
    }

    /// <inheritdoc/>
    public async Task PublishProjectConversationProjectionChangedAsync(
        string tenantId,
        long sourceVersion,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        if (!ChatBotProjectConversationHub.IsMailboxAssociationTenant(tenantId) || sourceVersion <= 0)
        {
            return;
        }

        string? safeCorrelation = ChatBotCorrelationId.TryParse(correlationId, out ChatBotCorrelationId parsed)
            ? parsed.Value
            : null;
        Dictionary<string, string> metadata = new(StringComparer.Ordinal)
        {
            ["sourceVersion"] = sourceVersion.ToString(CultureInfo.InvariantCulture),
        };
        if (safeCorrelation is not null)
        {
            metadata.Add("correlationId", safeCorrelation);
        }

        try
        {
            await _hubContext.Clients
                .Group(ChatBotProjectConversationHub.ProjectConversationDetailGroupFor(tenantId))
                .SendAsync(
                    ProjectConversationProjectionChange.DetailMethod,
                    ProjectConversationProjectionChange.ProjectionType,
                    tenantId,
                    null,
                    metadata,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort advisory signal; swallow.
        }
    }
}
