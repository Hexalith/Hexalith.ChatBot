using System.Security.Cryptography;
using System.Text;

using Ulid = ByteAether.Ulid.Ulid;

namespace Hexalith.ChatBot.Contracts.Identities;

/// <summary>Stable round identity shared by every reviewer of the same association revision.</summary>
public static class AssociationDecisionSlot
{
    /// <summary>Derives the ULID-shaped slot within a tenant's association stream.</summary>
    public static string ForRound(string associationId, long expectedRevision)
    {
        string round = FormattableString.Invariant($"chatbot.association-decision.v1|{associationId}|{expectedRevision}");
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(round));
        return Ulid.New(digest.AsSpan(0, 16)).ToString();
    }
}
