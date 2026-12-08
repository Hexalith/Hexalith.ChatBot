namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Captures metadata-only source identity for a controlled mailbox message. Tenant authority is supplied
/// by the authenticated gateway context, not by this command body.
/// </summary>
/// <param name="IntakeId">ChatBot-owned ULID for the mailbox intake aggregate.</param>
/// <param name="Source">Provider source identity and timestamp context.</param>
/// <param name="Recipients">Provider recipients preserved as source identity metadata.</param>
/// <param name="Attachments">Provider attachment references only; content bytes are out of scope.</param>
/// <param name="Authenticity">Optional provider-supplied authenticity/header metadata. Raw header values are excluded.</param>
/// <param name="ConsentBasis">Optional metadata-only consent/lawful-basis snapshot required when tenant policy mandates basis.</param>
/// <param name="DataClassContract">Optional field-level A6 data-class, retention, and legal-hold governance contract.</param>
public sealed record CaptureMailboxMessageIntake(
    string IntakeId,
    MailboxMessageSourceIdentity Source,
    IReadOnlyList<MailboxRecipientIdentity> Recipients,
    IReadOnlyList<MailboxAttachmentReference> Attachments,
    MailboxAuthenticityMetadata? Authenticity = null,
    MailboxIntakeConsentBasisSnapshot? ConsentBasis = null,
    MailboxSourceDataClassContract? DataClassContract = null) : IChatBotCommand;
