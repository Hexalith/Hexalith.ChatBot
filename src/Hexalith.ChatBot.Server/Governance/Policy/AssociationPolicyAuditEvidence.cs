using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>The controlled canonical owner's exact, time-bound audit participation.</summary>
/// <param name="Intent">The exact approval intent acknowledged by the audit participant.</param>
/// <param name="AuditReference">The safe audit participation reference.</param>
/// <param name="ObservedAtUtc">When the participant verified the audit in UTC.</param>
/// <param name="ExpiresAtUtc">When the participation lapses in UTC.</param>
/// <param name="Envelope">The metadata-only audit envelope offered for the joint append.</param>
internal sealed record AssociationPolicyAuditEvidence(
    AssociationPolicyApprovalIntent Intent,
    string AuditReference,
    DateTimeOffset ObservedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    AuditEnvelope Envelope);
