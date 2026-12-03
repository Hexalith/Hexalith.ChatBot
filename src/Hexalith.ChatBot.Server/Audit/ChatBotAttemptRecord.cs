namespace Hexalith.ChatBot.Server.Audit;

/// <summary>Metadata for one non-mutating attempt, with no wire payload, resource contents or mutation outcome.</summary>
/// <param name="TimestampUtc">Server observation time.</param>
/// <param name="TenantId">Trusted tenant or unavailable.</param>
/// <param name="Scope">Owner-authorized scope or unavailable.</param>
/// <param name="ActorId">Trusted actor or unavailable.</param>
/// <param name="ActorType">Closed actor category or unavailable.</param>
/// <param name="Operation">Catalog operation or unavailable.</param>
/// <param name="OperationId">Validated lifetime request ULID or unavailable. It does not imply a commit.</param>
/// <param name="DecisionSlotReference">Tenant-bound redacted reference for the owner-authorized slot or unavailable.</param>
/// <param name="Decision">Closed attempt category.</param>
/// <param name="ReasonCode">Closed code or unavailable.</param>
/// <param name="CorrelationId">Sanitized correlation token or unavailable.</param>
/// <param name="PolicyReference">Trusted policy snapshot/version reference or unavailable.</param>
/// <param name="EvidenceReferences">Validated metadata-only references or explicit unavailability.</param>
/// <param name="Origin">Known surface origin or unavailable.</param>
/// <param name="Redaction">Metadata-only redaction decision.</param>
/// <param name="Outcome">Denied or read requested; never represents a mutation or a completed read.</param>
internal sealed record ChatBotAttemptRecord(
    DateTimeOffset TimestampUtc,
    string TenantId,
    string Scope,
    string ActorId,
    string ActorType,
    string Operation,
    string OperationId,
    string DecisionSlotReference,
    ChatBotAttemptKind Decision,
    string ReasonCode,
    string CorrelationId,
    string PolicyReference,
    IReadOnlyList<string> EvidenceReferences,
    string Origin,
    string Redaction,
    string Outcome);
