using System.Diagnostics.CodeAnalysis;
using System.Net.Mail;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.Parties.Client.Abstractions;

namespace Hexalith.ChatBot.Server.Adapters.Parties;

/// <summary>The pinned Parties client has no exact, unique and current email binding proof.</summary>
internal sealed class PartiesParticipantDirectory(IPartiesQueryClient parties) : IParticipantDirectory
{
    /// <inheritdoc />
    public ValueTask<ParticipantDirectoryResolution> ResolveEmailEvidenceAsync(
        ParticipantDirectoryLookup lookup, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        cancellationToken.ThrowIfCancellationRequested();
        // Keep the adapter non-authorizing. An email search or eligibility lookup for a known ID
        // does not prove that this exact mailbox address currently and uniquely binds that Party.
        _ = parties;
        return ValueTask.FromResult(ParticipantDirectoryResolution.FromUnresolved(lookup,
            TryCanonicalizeEmailEvidence(lookup.AddressEvidence, out _)
                ? ParticipantResolutionBlockedReason.DirectoryDegraded
                : ParticipantResolutionBlockedReason.InvalidEvidence));
    }

    /// <summary>Accepts one plain mailbox address, never display-name or recipient-list syntax.</summary>
    internal static bool TryCanonicalizeEmailEvidence(string? value, [NotNullWhen(true)] out string? canonical)
    {
        canonical = null;
        if (value is not { Length: > 0 and <= 320 } || value.Any(char.IsControl) ||
            !MailAddress.TryCreate(value.Trim(), out MailAddress? address) ||
            !string.Equals(address.Address, value.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        canonical = address.Address;
        return true;
    }
}
