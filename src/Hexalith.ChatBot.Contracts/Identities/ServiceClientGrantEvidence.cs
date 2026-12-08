using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Identities;

public sealed record ServiceClientGrantEvidence(
    string ServiceClientId,
    ServiceClientClass ClientClass,
    string TenantId,
    string GrantId,
    IReadOnlyList<string> Scopes,
    DateTimeOffset ExpiresAt,
    ChatBotSurfaceOrigin SurfaceOrigin,
    string CommandSetVersion,
    string? DelegatedUserId,
    string? OAuthGrantEvidenceFingerprint,
    string? MailboxPatternRef = null,
    IReadOnlyList<string>? GrantedPermissions = null,
    int? RotationGeneration = null,
    string? PredecessorGrantId = null,
    string? KeyFingerprint = null,
    string? InitiatorActorId = null,
    string? ApproverActorId = null,
    string? PolicySnapshotId = null);
