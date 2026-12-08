namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>Revokes one current grant on its exact EventStore stream.</summary>
/// <param name="AuthorityKey">The deterministic grant stream id.</param>
/// <param name="GrantId">The issuance to revoke, preventing revocation of a later replacement.</param>
/// <param name="InitiatorPrincipalId">Optional initiating TenantOwner principal identifier for two-owner separation of duty.</param>
/// <param name="ApproverPrincipalId">Optional independent approving TenantOwner principal identifier for two-owner separation of duty.</param>
/// <param name="ExpectedRevision">Optional expected stream revision for optimistic concurrency.</param>
/// <param name="PolicySnapshotId">Optional governing policy snapshot identifier.</param>
/// <param name="CorrelationId">Optional correlation identifier for audit traceability.</param>
/// <param name="ReasonCode">Optional bounded safe reason code for audit traceability.</param>
/// <param name="PrincipalId">Optional grantee or service-client principal identifier for complete revocation audit refs.</param>
/// <param name="MailboxPatternRef">Optional bound mailbox pattern reference for complete revocation audit refs.</param>
/// <param name="GrantedPermissions">Optional granted permissions for complete revocation audit refs.</param>
/// <param name="ExpiresAt">Optional grant expiry timestamp (UTC) for complete revocation audit refs.</param>
public sealed record RevokeChatBotAuthority(
    string AuthorityKey,
    string GrantId,
    string? InitiatorPrincipalId = null,
    string? ApproverPrincipalId = null,
    long? ExpectedRevision = null,
    string? PolicySnapshotId = null,
    string? CorrelationId = null,
    string? ReasonCode = null,
    string? PrincipalId = null,
    string? MailboxPatternRef = null,
    IReadOnlyList<string>? GrantedPermissions = null,
    DateTimeOffset? ExpiresAt = null) : IChatBotCommand;
