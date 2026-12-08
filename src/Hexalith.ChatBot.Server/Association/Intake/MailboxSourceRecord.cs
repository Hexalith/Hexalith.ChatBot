using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Association.Intake;

/// <summary>
/// Write-once immutable domain record representing a captured inbound mailbox message source (R1/R2/R10).
/// Derived workflow transitions (rejected, deferred, failed, skipped, quarantined, needs-review) never mutate
/// this record, and capture infers zero Project association (<see cref="AssociatedProjectId"/> is always <see langword="null"/>).
/// </summary>
/// <param name="IntakeId">Canonical uppercase ULID identifying the captured mailbox intake record.</param>
/// <param name="ProviderMessageId">Stable provider message identifier.</param>
/// <param name="ProviderEventId">Optional provider event identifier associated with the intake delivery.</param>
/// <param name="InternetMessageId">RFC 5322 Internet Message-ID of the captured email.</param>
/// <param name="ConversationId">Provider conversation identifier.</param>
/// <param name="ThreadId">Optional provider thread identifier.</param>
/// <param name="MailboxId">Controlled mailbox identifier from which the message was captured.</param>
/// <param name="Sender">Captured sender participant identity metadata.</param>
/// <param name="Recipients">Captured recipient participant identities.</param>
/// <param name="CapturedAtUtc">Authoritative server-UTC capture timestamp.</param>
/// <param name="ReceivedAtUtc">UTC timestamp when the mailbox received the message.</param>
/// <param name="SentAtUtc">Optional UTC timestamp when the message was sent.</param>
/// <param name="CreatedAtUtc">Optional UTC timestamp when the provider created the message.</param>
/// <param name="AttachmentReferences">Metadata-only attachment references captured with the message.</param>
/// <param name="SourceTimezone">Optional source timezone identifier.</param>
/// <param name="SourceContext">Governed source context token identifying the intake surface.</param>
/// <param name="SourceProvenance">Authoritative source provenance token.</param>
/// <param name="DerivationKernelVersion">Deterministic derivation kernel version identifier.</param>
/// <param name="RedactionState">Current redaction state token for the captured record.</param>
/// <param name="RetentionClass">A6 data-class retention identifier bound to the source record.</param>
/// <param name="SchemaVersion">Schema version of the source capture metadata.</param>
/// <param name="ContentProvenance">Optional metadata-only subject and content digest provenance snapshot.</param>
/// <param name="Authenticity">Optional provider-supplied authentication and header inspection metadata.</param>
/// <param name="DelegatedSender">Optional delegated-sender metadata snapshot.</param>
/// <param name="ExternalSender">Optional external-sender resolution posture.</param>
/// <param name="ConsentBasis">Optional governed consent and lawful-basis metadata snapshot.</param>
/// <param name="DataClassContract">Optional approved A6 data-class, retention, and legal-hold contract snapshot.</param>
/// <param name="IntakeOutcomeState">Declared <see cref="MailboxIntakeOutcomeState"/> assigned at capture.</param>
/// <param name="AuthenticityReviewReasonCodes">Finite set of bounded authenticity review reason codes.</param>
/// <param name="AuthenticityVerdictProvenance">Verdict provenance token distinguishing unverified provider headers.</param>
/// <param name="AssociatedProjectId">Always <see langword="null"/> at capture; source capture infers zero Project association.</param>
public sealed record MailboxSourceRecord(
    string IntakeId,
    string ProviderMessageId,
    string? ProviderEventId,
    string InternetMessageId,
    string ConversationId,
    string? ThreadId,
    string MailboxId,
    MailboxParticipantIdentity Sender,
    IReadOnlyList<MailboxRecipientIdentity> Recipients,
    DateTimeOffset CapturedAtUtc,
    DateTimeOffset ReceivedAtUtc,
    DateTimeOffset? SentAtUtc,
    DateTimeOffset? CreatedAtUtc,
    IReadOnlyList<MailboxAttachmentReference> AttachmentReferences,
    string? SourceTimezone,
    string SourceContext,
    string SourceProvenance,
    string DerivationKernelVersion,
    string RedactionState,
    string RetentionClass,
    int SchemaVersion,
    MailboxContentProvenance? ContentProvenance,
    MailboxAuthenticityMetadata? Authenticity,
    MailboxDelegatedSenderSnapshot? DelegatedSender,
    MailboxExternalSenderPosture? ExternalSender,
    MailboxIntakeConsentBasisSnapshot? ConsentBasis,
    MailboxSourceDataClassContract? DataClassContract,
    MailboxIntakeOutcomeState IntakeOutcomeState,
    IReadOnlyList<string> AuthenticityReviewReasonCodes,
    string AuthenticityVerdictProvenance,
    string? AssociatedProjectId)
{
    /// <summary>Creates an immutable write-once <see cref="MailboxSourceRecord"/> from a captured intake event.</summary>
    /// <param name="captured">The committed <see cref="MailboxMessageIntakeCaptured"/> event.</param>
    /// <returns>The immutable <see cref="MailboxSourceRecord"/> with zero inferred Project association.</returns>
    public static MailboxSourceRecord FromCaptured(MailboxMessageIntakeCaptured captured)
    {
        ArgumentNullException.ThrowIfNull(captured);
        return new MailboxSourceRecord(
            captured.IntakeId,
            captured.ProviderMessageId,
            captured.ProviderEventId,
            captured.InternetMessageId,
            captured.ConversationId,
            captured.ThreadId,
            captured.MailboxId,
            captured.Sender,
            captured.Recipients,
            (captured.CapturedAtUtc ?? captured.ReceivedAtUtc).ToUniversalTime(),
            captured.ReceivedAtUtc.ToUniversalTime(),
            captured.SentAtUtc?.ToUniversalTime(),
            captured.CreatedAtUtc?.ToUniversalTime(),
            captured.AttachmentReferences,
            captured.SourceTimezone,
            captured.SourceContext,
            captured.SourceProvenance,
            captured.DerivationKernelVersion,
            captured.RedactionState,
            captured.RetentionClass,
            captured.SchemaVersion,
            captured.ContentProvenance,
            captured.Authenticity,
            captured.DelegatedSender,
            captured.ExternalSender,
            captured.ConsentBasis,
            captured.DataClassContract,
            captured.IntakeOutcomeState,
            captured.AuthenticityReviewReasonCodes ?? [],
            captured.AuthenticityVerdictProvenance ?? Governance.Mailbox.MailboxAuthenticityEvaluator.ProviderSuppliedUnverifiedProvenance,
            AssociatedProjectId: null);
    }
}
