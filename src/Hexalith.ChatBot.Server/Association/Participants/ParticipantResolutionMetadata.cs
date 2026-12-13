using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Association.Participants;

/// <summary>Closed, metadata-only values shared by the participant decision and projection seams.</summary>
internal static class ParticipantResolutionMetadata
{
    internal const string Kernel = "mailbox-participant-resolution.v2";

    /// <summary>Rejects legacy or differently cased workflow IDs at the exact stream boundary.</summary>
    internal static bool ValidWorkflow(string? value) => ParticipantResolutionId.TryParse(value, out var parsed) && parsed.Value == value;

    /// <summary>Accepts a bounded metadata token, never a mailbox address or a wildcard.</summary>
    internal static bool Safe(string? value) => AuditMetadata.IsSafeStableIdentifier(value) && value != "*" && !value!.Contains('@', StringComparison.Ordinal);

    /// <summary>When owner evidence uses a qualified Party reference, its tenant must agree with the explicit scope.</summary>
    internal static bool PartyMatchesTenant(string? value, string tenant)
    {
        if (!Safe(value)) { return false; }
        string[] pieces = value!.Split(':', 3);
        return pieces.Length != 3 || pieces[1] is not ("party" or "parties") || pieces[0] == tenant;
    }

    /// <summary>Closed safe next actions that cannot create a Party.</summary>
    internal static IReadOnlyList<ParticipantReviewAction> UnresolvedReviewActions { get; } = Array.AsReadOnly(new[]
    {
        ParticipantReviewAction.Link,
        ParticipantReviewAction.Reject,
        ParticipantReviewAction.Quarantine,
    });
}
