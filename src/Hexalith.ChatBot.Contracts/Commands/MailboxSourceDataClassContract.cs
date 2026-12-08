namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Field-level A6 data-class, retention, legal-hold, redaction, deletion, export, and surviving-metadata contract
/// bound to an immutable mailbox source capture (R2/R10/NFR52/NFR53).
/// </summary>
/// <param name="ContractVersion">Version token of the A6 mailbox source data-class contract.</param>
/// <param name="InventoryVersion">Version token of the approved <see cref="DataClassInventoryCatalog"/>.</param>
/// <param name="ApprovalStatus">Closed A6 approval status token; must be <c>approved-current</c> to permit persistence.</param>
/// <param name="ApprovalRef">Opaque non-<c>@</c> approval evidence reference for the A6 decision.</param>
/// <param name="SourceEmailDataClassId">Data class ID for source email metadata (<see cref="ComplianceRetentionClassIds.SourceEmailMetadata"/>).</param>
/// <param name="AttachmentDataClassId">Optional data class ID for attachments (<see cref="ComplianceRetentionClassIds.Attachments"/>).</param>
/// <param name="EvidenceSnapshotDataClassId">Optional data class ID for authenticity/evidence snapshots (<see cref="ComplianceRetentionClassIds.EvidenceSnapshots"/>).</param>
/// <param name="RetentionClassId">Retention class ID from <see cref="ComplianceRetentionClassIds"/>.</param>
/// <param name="RetentionWindowDays">Retention duration in days within approved compliance bounds.</param>
/// <param name="LegalHoldActive">Indicates whether an active legal hold prevents erasure or tombstoning.</param>
/// <param name="LegalHoldRef">Opaque legal-hold reference required when <paramref name="LegalHoldActive"/> is <see langword="true"/>.</param>
/// <param name="RedactionSensitivity">Redaction sensitivity token from <see cref="DataClassRedactionSensitivities"/>.</param>
/// <param name="DeletionBehavior">Deletion behavior token from <see cref="DataClassDeletionBehaviors"/>.</param>
/// <param name="ExportEligibility">Export eligibility token from <see cref="DataClassExportEligibilities"/>.</param>
/// <param name="SurvivingMetadataPolicyRef">Safe policy reference defining metadata that survives erasure/redaction.</param>
/// <param name="TenantPartitionPolicyRef">Optional safe policy reference identifying server-bound tenant partitioning.</param>
public sealed record MailboxSourceDataClassContract(
    string ContractVersion,
    string InventoryVersion,
    string ApprovalStatus,
    string ApprovalRef,
    string SourceEmailDataClassId,
    string? AttachmentDataClassId,
    string? EvidenceSnapshotDataClassId,
    string RetentionClassId,
    int RetentionWindowDays,
    bool LegalHoldActive,
    string? LegalHoldRef,
    string RedactionSensitivity,
    string DeletionBehavior,
    string ExportEligibility,
    string SurvivingMetadataPolicyRef,
    string? TenantPartitionPolicyRef = null)
{
    /// <summary>Current contract version token for A6 mailbox source governance.</summary>
    public const string CurrentContractVersion = "a6-mailbox-source-contract.v1";

    /// <summary>Exact approval status token required to admit protected persistence.</summary>
    public const string ApprovedCurrentStatus = "approved-current";
}
