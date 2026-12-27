using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Adapters.Parties;

/// <summary>
/// Authorized owner-context participant display snapshot read at query time and never persisted into domain events.
/// </summary>
/// <param name="DisplayKind">The owner-verified participant display classification.</param>
/// <param name="SafeDisplayLabel">Optional sanitized display label when authorized and fresh; null when redacted, stale, or unavailable.</param>
/// <param name="DisplayState">Visibility and freshness state of the participant display read.</param>
/// <param name="Freshness">Single freshness indicator for participant display metadata.</param>
/// <param name="ObservedAtUtc">UTC observation time for the owner-context display read.</param>
/// <param name="RedactedFields">Optional field-level redaction tokens (<c>display-label</c>, <c>party-id</c>, <c>source-role</c>, <c>evidence-reference</c>, <c>evidence-fingerprint</c>, <c>review-actions</c>).</param>
internal sealed record ParticipantDisplaySnapshot(
    ProjectConversationParticipantDisplayKind DisplayKind,
    string? SafeDisplayLabel,
    ParticipantDisplayState? DisplayState = null,
    SourceEvidenceFreshness? Freshness = null,
    DateTimeOffset? ObservedAtUtc = null,
    IReadOnlyList<string>? RedactedFields = null);
