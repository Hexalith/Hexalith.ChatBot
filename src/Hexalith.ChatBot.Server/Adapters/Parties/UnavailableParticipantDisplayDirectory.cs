using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Adapters.Parties;

/// <summary>
/// Fail-closed default participant display directory when no live owner-context Parties display reader is configured.
/// </summary>
internal sealed class UnavailableParticipantDisplayDirectory : IParticipantDisplayDirectory
{
    public Task<ParticipantDisplaySnapshot> GetSafeDisplayAsync(
        string tenantId,
        string partyId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(partyId);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new ParticipantDisplaySnapshot(
            ProjectConversationParticipantDisplayKind.RestrictedParticipant,
            null,
            ParticipantDisplayState.Unavailable,
            SourceEvidenceFreshness.Stale));
    }
}
