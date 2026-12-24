using System.Security.Cryptography;

using Hexalith.ChatBot.Server.Audit;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Streams;

namespace Hexalith.ChatBot.Server.Authorization;

/// <summary>Issues EventStore's purpose-specific proofs independently of the OIDC operation assertion.</summary>
internal sealed class ChatBotStreamReadProofSource(IConfiguration configuration, ISystemClock clock)
{
    /// <summary>Binds the proof to an exact owner stream.</summary>
    public string? Issue(StreamReadRequest request)
        => Issue(request.Domain, (key, now) => BoundStreamReadProof.Issue(request, "chatbot", key, now));

    /// <summary>Binds the proof to the owner query and its requester.</summary>
    public string? Issue(BoundOwnerQueryRequest request)
        => Issue(request.Query.Domain, (key, now) => BoundOwnerQueryProof.Issue(request, "chatbot", key, now));

    private string? Issue(string domain, Func<string, DateTimeOffset, string> issue)
    {
        string? privateKey = configuration["Authentication:BoundStreamRead:PrivateKey"];
        if (domain is not ("chatbot" or "projects" or "party" or "tenants") || string.IsNullOrWhiteSpace(privateKey))
        {
            return null;
        }

        try
        {
            return issue(privateKey, clock.UtcNow);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or CryptographicException)
        {
            return null;
        }
    }
}
