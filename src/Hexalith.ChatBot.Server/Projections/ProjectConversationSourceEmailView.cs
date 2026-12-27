using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Intake;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed record ProjectConversationSourceEmailView(
    string TenantId,
    string IntakeId,
    string SourceMailboxId,
    string SourceProviderMessageId,
    string? InternetMessageId,
    string SourceConversationId,
    string? SourceThreadId,
    DateTimeOffset SourceReceivedAtUtc,
    DateTimeOffset? SourceSentAtUtc,
    DateTimeOffset? SourceCreatedAtUtc,
    string? SourceTimezone,
    string SourceProvenanceDisplayToken,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    string SchemaVersion,
    long SourceVersion,
    string CorrelationId,
    MailboxAuthenticityMetadata? Authenticity = null,
    MailboxDelegatedSenderSnapshot? DelegatedSender = null,
    MailboxExternalSenderPosture? ExternalSender = null,
    DateTimeOffset? CapturedAtUtc = null,
    string? ProviderEventId = null,
    MailboxContentProvenance? ContentProvenance = null,
    MailboxIntakeConsentBasisSnapshot? ConsentBasis = null,
    MailboxSourceDataClassContract? DataClassContract = null,
    MailboxIntakeOutcomeState IntakeOutcomeState = MailboxIntakeOutcomeState.Captured,
    string? DerivationKernelVersion = null,
    string? SourceContext = null,
    int RecipientCount = 0,
    int AttachmentCount = 0)
{
    public const string CurrentSchemaVersion = "chatbot.project-conversation-source-email.v1";

    public static string KeyFor(string tenantId, string intakeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(intakeId);
        return $"{ProjectConversationKeySegment.Encode(tenantId)}:project-conversation-source-email:{ProjectConversationKeySegment.Encode(intakeId)}";
    }

    public static ProjectConversationSourceEmailView FromIntake(
        string tenantId,
        MailboxMessageIntakeCaptured captured,
        long sourceVersion,
        string correlationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(captured);

        return new ProjectConversationSourceEmailView(
            tenantId,
            captured.IntakeId,
            captured.MailboxId,
            captured.ProviderMessageId,
            string.IsNullOrWhiteSpace(captured.InternetMessageId) ? null : captured.InternetMessageId,
            captured.ConversationId,
            captured.ThreadId,
            captured.ReceivedAtUtc.ToUniversalTime(),
            captured.SentAtUtc?.ToUniversalTime(),
            captured.CreatedAtUtc?.ToUniversalTime(),
            captured.SourceTimezone,
            DisplayTokenFor(captured.SourceProvenance),
            captured.SourceProvenance,
            captured.RedactionState,
            captured.RetentionClass,
            CurrentSchemaVersion,
            sourceVersion,
            correlationId,
            captured.Authenticity,
            captured.DelegatedSender,
            captured.ExternalSender,
            (captured.CapturedAtUtc ?? captured.ReceivedAtUtc).ToUniversalTime(),
            captured.ProviderEventId,
            captured.ContentProvenance,
            captured.ConsentBasis,
            captured.DataClassContract,
            captured.IntakeOutcomeState,
            captured.DerivationKernelVersion,
            captured.SourceContext,
            captured.Recipients?.Count ?? 0,
            captured.AttachmentReferences?.Count ?? 0);
    }

    public static bool ShouldReplace(ProjectConversationSourceEmailView existing, ProjectConversationSourceEmailView incoming)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(incoming);
        return incoming.SourceVersion >= existing.SourceVersion;
    }

    private static string DisplayTokenFor(string sourceProvenance)
        => string.Equals(sourceProvenance, AssociationCandidateView.MailboxSourceProvenance, StringComparison.Ordinal)
            ? "Microsoft 365 mailbox"
            : "source-provenance-unavailable";
}
