namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Metadata-only consent and lawful-basis snapshot recorded before protected mailbox intake persistence (R20/FR20).
/// </summary>
/// <param name="SubjectKinds">Governed <see cref="ConsentSubjectKinds"/> tokens covered by this basis snapshot.</param>
/// <param name="Basis">Lawful basis token from <see cref="ConsentLawfulBases"/>.</param>
/// <param name="Purpose">Safe metadata token describing the governed processing purpose.</param>
/// <param name="PolicyVersion">Safe metadata token identifying the applied consent policy version.</param>
/// <param name="RetentionClass">Canonical retention class token from <see cref="ComplianceRetentionClassIds"/>.</param>
/// <param name="EvidenceReference">Opaque metadata reference or <c>sha256:</c> digest for consent evidence (never raw PII).</param>
/// <param name="RecordStatus">Record status token from <see cref="ConsentRecordStatuses"/>.</param>
/// <param name="ConsentRecordRef">Optional opaque identifier of the underlying governed consent record.</param>
public sealed record MailboxIntakeConsentBasisSnapshot(
    IReadOnlyList<string> SubjectKinds,
    string Basis,
    string Purpose,
    string PolicyVersion,
    string RetentionClass,
    string EvidenceReference,
    string RecordStatus = ConsentRecordStatuses.Active,
    string? ConsentRecordRef = null);
