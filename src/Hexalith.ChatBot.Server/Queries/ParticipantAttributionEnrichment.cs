using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Queries;

/// <summary>
/// Post-authorization owner-context attribution and field-level redaction enrichment for one participant conversation item.
/// </summary>
internal sealed record ParticipantAttributionEnrichment(
    ParticipantDisplayState DisplayState,
    SourceEvidenceFreshness Freshness,
    DateTimeOffset ObservedAtUtc,
    string AuthorityPosture,
    string? AuthorityUnavailableReason = null,
    string? SafeActorLabel = null,
    ProjectConversationActorKind? EffectiveActorKind = null,
    ProjectConversationParticipantDisplayKind? EffectiveDisplayKind = null,
    string? EffectiveParticipantRedactionState = null,
    string? EffectiveItemRedactionState = null,
    IReadOnlyList<string>? FieldRedactions = null,
    bool SuppressPartyId = false,
    bool SuppressSourceRole = false,
    bool SuppressEvidenceReference = false,
    bool SuppressEvidenceFingerprint = false,
    bool SuppressReviewActions = false);
