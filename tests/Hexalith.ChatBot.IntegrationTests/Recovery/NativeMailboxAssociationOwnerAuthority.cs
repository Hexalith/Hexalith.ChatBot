using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Queries;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

internal sealed class NativeMailboxAssociationOwnerAuthority(string tenant, string intake) : IChatBotOwnerAuthorityProvider
{
    public ValueTask<ChatBotOwnerAuthorityEvidence?> GetAuthorityAsync(ChatBotOwnerAuthorityRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return ValueTask.FromResult<ChatBotOwnerAuthorityEvidence?>(
            request.TenantId == tenant && request.PrincipalId == $"actor-{tenant}" && request.ActorClass == "human" &&
            request.Operation == ChatBotReadQueryTypes.MailboxAssociationContext &&
            (request.Owner == "Parties" && request.Authority == "identity" && request.ResourceId == request.PrincipalId ||
                request.Owner == "ChatBot" && request.Authority == "operation" && request.ResourceId == intake)
            ? new(request, "synthetic-mailbox-owner", "v1", now, now, now.AddMinutes(5), true, false)
            : null);
    }
}
