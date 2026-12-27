using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Intake;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed record ProjectConversationAttachmentSetView(
    string TenantId,
    string IntakeId,
    IReadOnlyList<ProjectConversationAttachmentReferenceView> Attachments,
    long SourceVersion,
    string CorrelationId)
{
    public static string KeyFor(string tenantId, string intakeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(intakeId);
        return $"{ProjectConversationKeySegment.Encode(tenantId)}:project-conversation-attachments:{ProjectConversationKeySegment.Encode(intakeId)}";
    }

    public static ProjectConversationAttachmentSetView FromIntake(
        string tenantId,
        MailboxMessageIntakeCaptured captured,
        long sourceVersion,
        string correlationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(captured);

        ProjectConversationAttachmentReferenceView[] attachments = captured.AttachmentReferences
            .Select((attachment, index) => ProjectConversationAttachmentReferenceView.FromReference(
                tenantId,
                captured.IntakeId,
                attachment,
                index,
                captured.RedactionState,
                captured.RetentionClass,
                sourceVersion,
                correlationId))
            .ToArray();

        return new ProjectConversationAttachmentSetView(
            tenantId,
            captured.IntakeId,
            attachments,
            sourceVersion,
            correlationId);
    }

    /// <summary>Folds one storage or scan outcome against the latest committed set.</summary>
    internal ProjectConversationAttachmentSetView Apply(
        Func<ProjectConversationAttachmentReferenceView, ProjectConversationAttachmentReferenceView> update,
        long version, string correlation)
    {
        var next = Attachments.Select(update).ToArray();
        return next.SequenceEqual(Attachments) ? this : this with
        {
            Attachments = next,
            SourceVersion = Math.Max(SourceVersion, version),
            CorrelationId = correlation,
        };
    }

    public static bool ShouldReplace(ProjectConversationAttachmentSetView existing, ProjectConversationAttachmentSetView incoming)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(incoming);
        // The source is immutable. A redelivered intake must not erase a later owner
        // fence, scan, or confirmed reference even at the same projection revision.
        return incoming.SourceVersion >= existing.SourceVersion &&
            !existing.Attachments.Any(static item => item.StorageProjectId is not null ||
                item.StorageStatus != ProjectConversationAttachmentStatus.Pending || item.SafetyGateEvaluated);
    }
}
