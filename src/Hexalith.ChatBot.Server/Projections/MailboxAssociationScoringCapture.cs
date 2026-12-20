using Hexalith.ChatBot.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Transient metadata from the same authoritative event as the verified association context.</summary>
/// <param name="Context">The normalized capture view and provenance digest.</param>
/// <param name="SourceContext">The canonical source selector used to match a tenant rule.</param>
/// <param name="ExternalSender">The external-sender posture recorded at intake.</param>
/// <param name="Authenticity">The authenticity evidence recorded at intake.</param>
/// <param name="CapturedAtUtc">Authoritative in-memory capture timestamp populated only when the view is current.</param>
internal sealed record MailboxAssociationScoringCapture(
    MailboxAssociationContextView Context,
    string SourceContext,
    MailboxExternalSenderPosture? ExternalSender,
    MailboxAuthenticityMetadata? Authenticity,
    DateTimeOffset? CapturedAtUtc = null);
