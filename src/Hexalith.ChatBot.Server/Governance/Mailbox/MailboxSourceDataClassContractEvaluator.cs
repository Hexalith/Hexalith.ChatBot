using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Pure fail-closed evaluator verifying that a mailbox intake command binds an approved A6 field-level
/// data-class, retention, legal-hold, redaction, deletion, export, and surviving-metadata contract matching
/// <see cref="DataClassInventoryCatalog.Published"/> (R2/R10/NFR52/NFR53).
/// </summary>
internal sealed class MailboxSourceDataClassContractEvaluator
{
    private readonly DataClassInventory _inventory;
    private readonly IReadOnlyDictionary<string, DataClassClassification> _publishedById;

    /// <summary>Initializes a new instance using <see cref="DataClassInventoryCatalog.Published"/>.</summary>
    public MailboxSourceDataClassContractEvaluator()
        : this(DataClassInventoryCatalog.Published)
    {
    }

    /// <summary>Initializes a new instance against an explicit data-class inventory.</summary>
    /// <param name="inventory">The canonical data-class inventory to validate contracts against.</param>
    public MailboxSourceDataClassContractEvaluator(DataClassInventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        _inventory = inventory;
        _publishedById = inventory.Classifications.ToDictionary(
            static classification => classification.DataClassId,
            StringComparer.Ordinal);
    }

    /// <summary>Evaluates the A6 data-class contract bound to a mailbox capture command.</summary>
    /// <param name="command">The mailbox intake command.</param>
    /// <returns>The deterministic fail-closed <see cref="MailboxSourceDataClassContractDecision"/>.</returns>
    public MailboxSourceDataClassContractDecision Evaluate(CaptureMailboxMessageIntake command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return Evaluate(command.DataClassContract, command.Attachments is { Count: > 0 }, command.Authenticity is not null);
    }

    /// <summary>Revalidates the committed data-class snapshot without reconstructing the capture command.</summary>
    internal MailboxSourceDataClassContractDecision Evaluate(MailboxSourceDataClassContract? contract, bool hasAttachments, bool hasAuthenticity)
    {
        if (contract is null)
        {
            return Unapproved();
        }

        if (!_publishedById.TryGetValue(ComplianceRetentionClassIds.SourceEmailMetadata, out DataClassClassification? sourceClass))
        {
            return Unapproved();
        }

        if (!string.Equals(contract.ApprovalStatus, MailboxSourceDataClassContract.ApprovedCurrentStatus, StringComparison.Ordinal) ||
            !string.Equals(contract.InventoryVersion, _inventory.Version, StringComparison.Ordinal) ||
            MailboxSourceActivationEvaluator.SanitizeNoAtToken(contract.ContractVersion) is null ||
            MailboxSourceActivationEvaluator.SanitizeNoAtToken(contract.ApprovalRef) is null ||
            !string.Equals(contract.SourceEmailDataClassId, ComplianceRetentionClassIds.SourceEmailMetadata, StringComparison.Ordinal) ||
            !string.Equals(contract.RetentionClassId, ComplianceRetentionClassIds.SourceEmailMetadata, StringComparison.Ordinal) ||
            contract.RetentionWindowDays is < ComplianceAdministrationSchema.MinimumRetentionWindowDays or > ComplianceAdministrationSchema.MaximumRetentionWindowDays ||
            !string.Equals(contract.RedactionSensitivity, sourceClass.RedactionSensitivity, StringComparison.Ordinal) ||
            !string.Equals(contract.DeletionBehavior, sourceClass.DeletionBehavior, StringComparison.Ordinal) ||
            !string.Equals(contract.ExportEligibility, sourceClass.ExportEligibility, StringComparison.Ordinal) ||
            MailboxSourceActivationEvaluator.SanitizeNoAtToken(contract.SurvivingMetadataPolicyRef) is null ||
            (contract.TenantPartitionPolicyRef is not null && MailboxSourceActivationEvaluator.SanitizeNoAtToken(contract.TenantPartitionPolicyRef) is null))
        {
            return Unapproved();
        }

        if (contract.LegalHoldActive)
        {
            if (MailboxSourceActivationEvaluator.SanitizeNoAtToken(contract.LegalHoldRef) is null)
            {
                return Unapproved();
            }
        }
        else if (contract.LegalHoldRef is not null)
        {
            return Unapproved();
        }

        List<string> boundDataClasses = [ComplianceRetentionClassIds.SourceEmailMetadata];

        if (hasAttachments)
        {
            if (!string.Equals(contract.AttachmentDataClassId, ComplianceRetentionClassIds.Attachments, StringComparison.Ordinal) ||
                !_publishedById.ContainsKey(ComplianceRetentionClassIds.Attachments))
            {
                return Unapproved();
            }

            boundDataClasses.Add(ComplianceRetentionClassIds.Attachments);
        }
        else if (contract.AttachmentDataClassId is not null)
        {
            if (!string.Equals(contract.AttachmentDataClassId, ComplianceRetentionClassIds.Attachments, StringComparison.Ordinal) ||
                !_publishedById.ContainsKey(ComplianceRetentionClassIds.Attachments))
            {
                return Unapproved();
            }

            boundDataClasses.Add(ComplianceRetentionClassIds.Attachments);
        }

        if (hasAuthenticity)
        {
            if (!string.Equals(contract.EvidenceSnapshotDataClassId, ComplianceRetentionClassIds.EvidenceSnapshots, StringComparison.Ordinal) ||
                !_publishedById.ContainsKey(ComplianceRetentionClassIds.EvidenceSnapshots))
            {
                return Unapproved();
            }

            boundDataClasses.Add(ComplianceRetentionClassIds.EvidenceSnapshots);
        }
        else if (contract.EvidenceSnapshotDataClassId is not null)
        {
            if (!string.Equals(contract.EvidenceSnapshotDataClassId, ComplianceRetentionClassIds.EvidenceSnapshots, StringComparison.Ordinal) ||
                !_publishedById.ContainsKey(ComplianceRetentionClassIds.EvidenceSnapshots))
            {
                return Unapproved();
            }

            boundDataClasses.Add(ComplianceRetentionClassIds.EvidenceSnapshots);
        }

        List<string> refs =
        [
            $"a6-contract:{contract.ContractVersion}",
            $"a6-inventory:{contract.InventoryVersion}",
            $"a6-approval:{contract.ApprovalRef}",
            $"a6-retention-class:{contract.RetentionClassId}",
            $"a6-redaction-sensitivity:{contract.RedactionSensitivity}",
            $"a6-deletion-behavior:{contract.DeletionBehavior}",
            $"a6-export-eligibility:{contract.ExportEligibility}",
            $"a6-legal-hold:{contract.LegalHoldActive.ToString().ToLowerInvariant()}",
            $"a6-surviving-metadata:{contract.SurvivingMetadataPolicyRef}",
        ];
        if (contract.LegalHoldRef is not null)
        {
            refs.Add($"a6-legal-hold-ref:{contract.LegalHoldRef}");
        }

        if (contract.TenantPartitionPolicyRef is not null)
        {
            refs.Add($"a6-tenant-partition:{contract.TenantPartitionPolicyRef}");
        }

        foreach (string dataClassId in boundDataClasses)
        {
            refs.Add($"a6-data-class:{dataClassId}");
        }

        return new MailboxSourceDataClassContractDecision(
            IsApproved: true,
            MailboxIntakeOutcomeState.Captured,
            "a6_contract_approved",
            contract.RetentionClassId,
            contract.LegalHoldActive,
            contract.LegalHoldRef,
            contract.SurvivingMetadataPolicyRef,
            boundDataClasses,
            refs);
    }

    private static MailboxSourceDataClassContractDecision Unapproved()
        => new(
            IsApproved: false,
            MailboxIntakeOutcomeState.Terminal,
            ChatBotMessageCodes.A6ContractUnapproved,
            EffectiveRetentionClassId: null,
            LegalHoldActive: false,
            LegalHoldRef: null,
            SurvivingMetadataPolicyRef: null,
            BoundDataClassIds: [],
            SafeMetadataRefs: []);
}
