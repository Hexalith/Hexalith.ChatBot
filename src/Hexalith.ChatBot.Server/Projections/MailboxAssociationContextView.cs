namespace Hexalith.ChatBot.Server.Projections;

/// <summary>
/// The minimum deterministic association input. Its sequence is from the capture stream, never the association
/// stream. Participant, content, attachment and Project data stay outside this projection.
/// </summary>
internal sealed record MailboxAssociationContextView(
    string TenantId,
    string IntakeId,
    long SourceVersion,
    string SourceEventId,
    string SourceProvenance,
    string SourceDerivationVersion,
    int SourceSchemaVersion,
    string SchemaVersion,
    string DerivationVersion,
    string RedactionState,
    string RetentionClass,
    string CorrelationId,
    string Status,
    string CaptureDigest,
    string MailboxId,
    string ConversationId,
    string? ThreadId)
{
    /// <summary>The current derived schema.</summary>
    public const string CurrentSchema = "chatbot.mailbox-association-context.v1";

    /// <summary>The current deterministic derivation version.</summary>
    public const string CurrentDerivation = "mailbox-association-context.fold.v1";
}
