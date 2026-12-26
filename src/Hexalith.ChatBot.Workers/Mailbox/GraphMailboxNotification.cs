namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// Metadata from a Graph notification. Delta tokens remain opaque provider state.
/// </summary>
/// <param name="MailboxId">Controlled mailbox provider id.</param>
/// <param name="ProviderMessageId">Provider message id.</param>
/// <param name="OpaqueProviderState">Opaque Graph delta/change-notification state, never parsed or surfaced.</param>
/// <param name="ProviderEventId">Optional distinct provider notification/event identifier.</param>
/// <param name="FolderName">Optional provider folder name evaluated against explicit out-of-scope rules.</param>
/// <param name="EventKind">Optional provider event kind evaluated against explicit out-of-scope rules.</param>
public sealed record GraphMailboxNotification(
    string MailboxId,
    string ProviderMessageId,
    string? OpaqueProviderState,
    string? ProviderEventId = null,
    string? FolderName = null,
    string? EventKind = null);
