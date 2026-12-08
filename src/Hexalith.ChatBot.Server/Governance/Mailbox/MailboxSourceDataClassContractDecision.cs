using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Pure fail-closed A6 field-level data-class and retention contract decision for mailbox intake (R2/R10/NFR52/NFR53).
/// </summary>
/// <param name="IsApproved">Indicates whether an approved A6 data-class contract is bound and matches <see cref="Hexalith.ChatBot.Contracts.Commands.DataClassInventoryCatalog.Published"/>.</param>
/// <param name="OutcomeState"><c>Captured</c> when approved; <c>Terminal</c> when unapproved or invalid.</param>
/// <param name="ReasonCode">Bounded safe reason code (<c>a6_contract_approved</c> or <c>a6_contract_unapproved</c>).</param>
/// <param name="EffectiveRetentionClassId">Bound retention class ID when approved.</param>
/// <param name="LegalHoldActive">Indicates whether an active legal hold applies.</param>
/// <param name="LegalHoldRef">Safe legal-hold reference when legal hold is active.</param>
/// <param name="SurvivingMetadataPolicyRef">Safe surviving-metadata policy reference when approved.</param>
/// <param name="BoundDataClassIds">Canonical data-class IDs bound to this intake record.</param>
/// <param name="SafeMetadataRefs">Metadata-only non-<c>@</c> references suitable for audit and persistence.</param>
internal sealed record MailboxSourceDataClassContractDecision(
    bool IsApproved,
    MailboxIntakeOutcomeState OutcomeState,
    string ReasonCode,
    string? EffectiveRetentionClassId,
    bool LegalHoldActive,
    string? LegalHoldRef,
    string? SurvivingMetadataPolicyRef,
    IReadOnlyList<string> BoundDataClassIds,
    IReadOnlyList<string> SafeMetadataRefs);
