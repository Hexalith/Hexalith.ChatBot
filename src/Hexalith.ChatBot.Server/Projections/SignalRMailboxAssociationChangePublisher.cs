using System.Globalization;

using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;

using Microsoft.AspNetCore.SignalR;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Broadcasts the bounded, FrontComposer-compatible mailbox association invalidation after commit.</summary>
internal sealed class SignalRMailboxAssociationChangePublisher(
    IHubContext<ChatBotProjectConversationHub> hub) : IMailboxAssociationChangePublisher
{
    /// <inheritdoc />
    public Task PublishChangedAsync(string tenantId, long sourceVersion, string correlationId, CancellationToken cancellationToken = default)
    {
        if (!ChatBotProjectConversationHub.IsMailboxAssociationTenant(tenantId) || sourceVersion <= 0)
        {
            return Task.CompletedTask;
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

        // The projection's post-commit caller handles delivery failure through its safe diagnostics.
        return hub.Clients.Group(ChatBotProjectConversationHub.MailboxAssociationGroupFor(tenantId))
            .SendAsync(
                MailboxAssociationProjectionChange.DetailMethod,
                MailboxAssociationProjectionChange.ProjectionType,
                tenantId,
                null,
                metadata,
                cancellationToken);
    }
}
