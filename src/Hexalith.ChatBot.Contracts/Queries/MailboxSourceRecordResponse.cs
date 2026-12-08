using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>
/// Authorized, metadata-only read projection of an immutable captured mailbox source record (R10).
/// Contains zero plaintext email content, zero raw participant email addresses, and zero inferred Project association.
/// </summary>
/// <param name="IntakeId">ChatBot-owned canonical ULID for the captured mailbox source record.</param>
/// <param name="MailboxId">Controlled mailbox identifier.</param>
/// <param name="ProviderMessageId">Opaque provider message identifier.</param>
/// <param name="ProviderEventId">Optional distinct provider event identifier.</param>
/// <param name="InternetMessageIdDigestSha256">Optional <c>sha256:</c> digest of the RFC Internet-Message-ID (never raw <c>@</c>).</param>
/// <param name="ConversationId">Provider conversation identifier.</param>
/// <param name="ThreadId">Optional provider thread identifier.</param>
/// <param name="CapturedAtUtc">Server-UTC timestamp when the source record was durably captured.</param>
/// <param name="ReceivedAtUtc">Provider received timestamp in UTC.</param>
/// <param name="SentAtUtc">Optional provider sent timestamp in UTC.</param>
/// <param name="CreatedAtUtc">Optional provider created timestamp in UTC.</param>
/// <param name="SourceTimezone">Optional preserved source timezone context.</param>
/// <param name="SourceContext">Opaque provider fetch context.</param>
/// <param name="SourceProvenance">Source provenance token.</param>
/// <param name="DerivationKernelVersion">Intake derivation kernel version token.</param>
/// <param name="RedactionState">Effective redaction state under retention/legal-hold policy.</param>
/// <param name="RetentionClass">Effective retention class token.</param>
/// <param name="LegalHoldActive">Indicates whether an active legal hold protects this immutable record.</param>
/// <param name="LegalHoldRef">Optional opaque legal-hold reference when legal hold is active.</param>
/// <param name="IsTombstoned">Indicates whether non-surviving provenance fields were tombstoned under retention/redaction policy.</param>
/// <param name="SurvivingMetadataPolicyRef">Optional surviving-metadata policy reference.</param>
/// <param name="IntakeOutcomeState">Declared intake outcome state at capture time.</param>
/// <param name="RecipientCount">Count of preserved recipients without exposing raw addresses.</param>
/// <param name="AttachmentCount">Count of preserved attachment references without exposing attachment bytes.</param>
/// <param name="SchemaVersion">Read-model schema version token.</param>
/// <param name="SourceVersion">Monotonic source event sequence number.</param>
/// <param name="ContentProvenance">Optional metadata-only subject/content provenance summary (redacted when tombstoned).</param>
/// <param name="Authenticity">Optional passthrough authenticity metadata (redacted when tombstoned).</param>
/// <param name="DelegatedSenderState">Optional delegated sender posture state.</param>
/// <param name="DelegateDigestSha256">Optional opaque <c>sha256:</c> digest of delegated sender identity (never raw <c>@</c>).</param>
/// <param name="PrincipalForDigestSha256">Optional opaque <c>sha256:</c> digest of mailbox owner principal identity (never raw <c>@</c>).</param>
/// <param name="ExternalSender">Optional external-sender flag.</param>
/// <param name="PartyResolutionState">Optional external-sender party resolution state.</param>
/// <param name="ConsentBasis">Optional metadata-only consent/lawful-basis snapshot recorded at capture.</param>
/// <param name="DataClassContract">Optional field-level A6 data-class contract bound at capture.</param>
public sealed record MailboxSourceRecordResponse(
    string IntakeId,
    string MailboxId,
    string ProviderMessageId,
    string? ProviderEventId,
    string? InternetMessageIdDigestSha256,
    string ConversationId,
    string? ThreadId,
    DateTimeOffset CapturedAtUtc,
    DateTimeOffset ReceivedAtUtc,
    DateTimeOffset? SentAtUtc,
    DateTimeOffset? CreatedAtUtc,
    string? SourceTimezone,
    string SourceContext,
    string SourceProvenance,
    string DerivationKernelVersion,
    string RedactionState,
    string RetentionClass,
    bool LegalHoldActive,
    string? LegalHoldRef,
    bool IsTombstoned,
    string? SurvivingMetadataPolicyRef,
    MailboxIntakeOutcomeState IntakeOutcomeState,
    int RecipientCount,
    int AttachmentCount,
    string SchemaVersion,
    long SourceVersion,
    MailboxContentProvenance? ContentProvenance = null,
    MailboxAuthenticityMetadata? Authenticity = null,
    MailboxDelegatedSenderState? DelegatedSenderState = null,
    string? DelegateDigestSha256 = null,
    string? PrincipalForDigestSha256 = null,
    bool? ExternalSender = null,
    MailboxPartyResolutionState? PartyResolutionState = null,
    MailboxIntakeConsentBasisSnapshot? ConsentBasis = null,
    MailboxSourceDataClassContract? DataClassContract = null);
