using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Intake;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed record ProjectConversationAttachmentReferenceView(
    string TenantId,
    string IntakeId,
    string ProviderAttachmentId,
    int Ordinal,
    string? SafeDisplayName,
    string? ContentType,
    long? SizeInBytes,
    ProjectConversationAttachmentStatus CaptureStatus,
    ProjectConversationAttachmentStatus StorageStatus,
    ProjectConversationAttachmentStatus ScanStatus,
    string? FolderId,
    string? FileId,
    string DuplicateState,
    string RetryState,
    string AiContextEligibility,
    IReadOnlyList<string> AllowedActions,
    string SafeNextAction,
    string ReasonCode,
    string RedactionState,
    string RetentionClass,
    long SourceVersion,
    string CorrelationId,
    long StorageSourceVersion = 0,
    long ScanSourceVersion = 0,
    bool SafetyGateEvaluated = false,
    string? StorageProjectId = null,
    string? StorageAssociationId = null,
    string? SubmissionFenceId = null)
{
    public static string KeyFor(string tenantId, string intakeId, int ordinal, string providerAttachmentId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(intakeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerAttachmentId);
        return $"{tenantId}:project-conversation-attachment:{intakeId}:{ordinal}:{ProjectConversationStableId.Hash(providerAttachmentId)}";
    }

    public static ProjectConversationAttachmentReferenceView FromReference(
        string tenantId,
        string intakeId,
        MailboxAttachmentReference reference,
        int ordinal,
        string redactionState,
        string retentionClass,
        long sourceVersion,
        string correlationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(intakeId);
        ArgumentNullException.ThrowIfNull(reference);

        bool metadataVisible = IsMetadataVisible(redactionState);
        string? safeName = metadataVisible ? SafeDisplayNameText(reference.Name, maxLength: 256) : null;
        string? safeContentType = metadataVisible ? SafeMetadataText(reference.ContentType, maxLength: 120) : null;
        long? safeSize = metadataVisible && reference.SizeInBytes is >= 0 ? reference.SizeInBytes : null;
        string derivedMetadataState = metadataVisible ? "not-evaluated" : "redacted";
        string retryState = metadataVisible ? "not-retryable" : "redacted";

        return new ProjectConversationAttachmentReferenceView(
            tenantId,
            intakeId,
            reference.ProviderAttachmentId,
            ordinal,
            safeName,
            safeContentType,
            safeSize,
            ProjectConversationAttachmentStatus.Captured,
            ProjectConversationAttachmentStatus.Pending,
            ProjectConversationAttachmentStatus.Pending,
            null,
            null,
            derivedMetadataState,
            retryState,
            derivedMetadataState,
            [],
            "none",
            "attachment_scan_pending",
            redactionState,
            retentionClass,
            sourceVersion,
            correlationId,
            sourceVersion,
            sourceVersion,
            false);
    }

    public string StableMaterializedIdFor(string associationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(associationId);
        return $"attachment:{associationId}:{Ordinal}:{ProjectConversationStableId.Hash(ProviderAttachmentId)}";
    }

    /// <summary>Only a pristine intake reference may be joined without an established owner.</summary>
    internal bool IsForOwner(string projectId, string associationId)
        => StorageProjectId == projectId && StorageAssociationId == associationId ||
            StorageProjectId is null && StorageAssociationId is null && !SafetyGateEvaluated &&
            StorageStatus == ProjectConversationAttachmentStatus.Pending && RetryState != "awaiting-confirmation";

    public bool MatchesStorageOutcome(ProjectConversationAttachmentStorageOutcomeView outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return string.Equals(TenantId, outcome.TenantId, StringComparison.Ordinal) &&
            string.Equals(IntakeId, outcome.IntakeId, StringComparison.Ordinal) &&
            string.Equals(ProviderAttachmentId, outcome.ProviderAttachmentId, StringComparison.Ordinal) &&
            Ordinal == outcome.Ordinal;
    }

    public ProjectConversationAttachmentReferenceView WithStorageOutcome(ProjectConversationAttachmentStorageOutcomeView outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (!MatchesStorageOutcome(outcome) || !IsForOwner(outcome.ProjectId, outcome.AssociationId) ||
            outcome.SourceVersion < StorageSourceVersion)
        {
            return this;
        }

        if (outcome.SubmissionFenceId is { } fence)
        {
            if (outcome.BeforeSubmission is not { } prior || !prior.MatchesStorageOutcome(outcome)) { return this; }
            if (outcome.UndoUnsubmitted)
            {
                // Restore the prior ownership and status at the fence revision. Both the page
                // materializer and the storage writer must still reject older outcomes.
                return SubmissionFenceId == fence && RetryState == "awaiting-confirmation"
                    ? prior with { SourceVersion = SourceVersion, StorageSourceVersion = StorageSourceVersion }
                    : this;
            }
            // Revalidate the snapshot on every conditional save. Never replace a pending upload
            // even if its owner, source version and correlation match this invocation.
            if (SubmissionFenceId is not null || RetryState == "awaiting-confirmation" ||
                this with { AllowedActions = prior.AllowedActions } != prior ||
                !AllowedActions.SequenceEqual(prior.AllowedActions, StringComparer.Ordinal))
            {
                return this;
            }
        }

        if (StorageStatus is ProjectConversationAttachmentStatus.Captured &&
            outcome.StorageStatus is not ProjectConversationAttachmentStatus.Captured &&
            !string.IsNullOrWhiteSpace(FolderId) &&
            !string.IsNullOrWhiteSpace(FileId))
        {
            return this;
        }

        bool metadataVisible = IsMetadataVisible(RedactionState);
        bool preserveSafetyState = SafetyGateEvaluated &&
            (ScanSourceVersion > outcome.SourceVersion || IsTerminalSafetyState(ScanStatus));
        return this with
        {
            StorageProjectId = outcome.ProjectId,
            StorageAssociationId = outcome.AssociationId,
            SubmissionFenceId = outcome.SubmissionFenceId,
            StorageStatus = outcome.StorageStatus,
            FolderId = metadataVisible ? outcome.FolderId : null,
            FileId = metadataVisible ? outcome.FileId : null,
            DuplicateState = SafeMetadataToken(outcome.DuplicateState, DuplicateState),
            RetryState = SafeMetadataToken(outcome.RetryState, RetryState),
            AiContextEligibility = preserveSafetyState
                ? AiContextEligibility
                : SafeMetadataToken(outcome.AiContextEligibility, AiContextEligibility),
            AllowedActions = preserveSafetyState ? AllowedActions : outcome.AllowedActions
                .Where(static action => SafeMetadataToken(action, string.Empty).Length > 0)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray(),
            SourceVersion = Math.Max(SourceVersion, outcome.SourceVersion),
            StorageSourceVersion = outcome.SourceVersion,
            CorrelationId = outcome.CorrelationId,
        };
    }

    public bool MatchesSafetyOutcome(ProjectConversationAttachmentSafetyOutcomeView outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return string.Equals(TenantId, outcome.TenantId, StringComparison.Ordinal) &&
            string.Equals(IntakeId, outcome.IntakeId, StringComparison.Ordinal) &&
            string.Equals(ProviderAttachmentId, outcome.ProviderAttachmentId, StringComparison.Ordinal) &&
            Ordinal == outcome.Ordinal;
    }

    public ProjectConversationAttachmentReferenceView WithSafetyOutcome(ProjectConversationAttachmentSafetyOutcomeView outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (!MatchesSafetyOutcome(outcome) || !IsForOwner(outcome.ProjectId, outcome.AssociationId) ||
            outcome.SourceVersion < ScanSourceVersion)
        {
            return this;
        }

        if (IsTerminalSafetyState(ScanStatus) &&
            !outcome.SupersedesTerminalState &&
            outcome.ScanStatus is ProjectConversationAttachmentStatus.Captured)
        {
            return this;
        }

        bool metadataVisible = IsMetadataVisible(RedactionState);
        return this with
        {
            StorageProjectId = outcome.ProjectId,
            StorageAssociationId = outcome.AssociationId,
            SubmissionFenceId = RetryState == "awaiting-confirmation" ? SubmissionFenceId : null,
            ScanStatus = outcome.ScanStatus,
            RetryState = RetryState == "awaiting-confirmation" ? RetryState : SafeMetadataToken(outcome.RetryState, RetryState),
            AiContextEligibility = metadataVisible
                ? SafeMetadataToken(outcome.AiContextEligibility, AiContextEligibility)
                : "redacted",
            AllowedActions = metadataVisible
                ? outcome.AllowedActions
                    .Where(static action => SafeMetadataToken(action, string.Empty).Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToArray()
                : [],
            SafeNextAction = SafeMetadataToken(outcome.SafeNextAction, SafeNextAction),
            ReasonCode = SafeMetadataToken(outcome.ReasonCode, ReasonCode),
            SourceVersion = Math.Max(SourceVersion, outcome.SourceVersion),
            ScanSourceVersion = outcome.SourceVersion,
            SafetyGateEvaluated = true,
            CorrelationId = outcome.CorrelationId,
        };
    }

    private static bool IsTerminalSafetyState(ProjectConversationAttachmentStatus status)
        => status is ProjectConversationAttachmentStatus.Unsafe or
            ProjectConversationAttachmentStatus.Rejected or
            ProjectConversationAttachmentStatus.Failed;

    private static bool IsMetadataVisible(string redactionState)
        => string.Equals(redactionState, "metadata_only", StringComparison.Ordinal);

    private static string? SafeMetadataText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string sanitized = new(value
            .Where(static character => !char.IsControl(character))
            .Take(maxLength)
            .ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? null : sanitized.Trim();
    }

    private static string? SafeDisplayNameText(string? value, int maxLength)
    {
        string? sanitized = SafeMetadataText(value, maxLength);
        if (sanitized is null)
        {
            return null;
        }

        string fileName = sanitized
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault() ?? sanitized;
        return fileName is "." or ".." ? null : fileName;
    }

    private static string SafeMetadataToken(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            value.Any(static character => char.IsControl(character) || char.IsWhiteSpace(character) ||
                !(char.IsLetterOrDigit(character) || character is '_' or '-')))
        {
            return fallback;
        }

        return value;
    }
}
