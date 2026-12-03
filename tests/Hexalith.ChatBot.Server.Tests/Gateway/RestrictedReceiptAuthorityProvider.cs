using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Tests.TrustedAuthority;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

internal sealed class RestrictedReceiptAuthorityProvider(ISystemClock clock, string? denied, bool changedEvidence = false) : IChatBotOwnerAuthorityProvider
{
    internal List<ChatBotOwnerAuthorityRequest> Requests { get; } = [];

    public async ValueTask<ChatBotOwnerAuthorityEvidence?> GetAuthorityAsync(ChatBotOwnerAuthorityRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        if (request.ResourceId == denied)
        {
            return null;
        }
        ChatBotOwnerAuthorityEvidence? evidence = await new RegressionOwnerAuthorityProvider(clock)
            .GetAuthorityAsync(request, cancellationToken).ConfigureAwait(false);
        return changedEvidence && evidence is not null ? evidence with { Version = "v2" } : evidence;
    }
}
