using Hexalith.ChatBot.Server.Authorization;

namespace Hexalith.ChatBot.Server.Gateway.Receipts;

/// <summary>Read-only access to the owner transaction's verified terminal receipt. No live owner binding is qualified.</summary>
internal interface IChatBotCommittedReceiptReader
{
    /// <summary>
    /// Looks up a lifetime identity only in the currently authorized tenant and actor partition. Return null only for
    /// authoritative absence, and fail on ambiguity or an unavailable dependency. Implementations must verify the
    /// owner co-commit before returning and never use admission records, projections, or recovery data as a receipt.
    /// </summary>
    ValueTask<ChatBotCommittedReceipt?> ReadAsync(ChatBotAuthorityPrincipal authority, string operationId, CancellationToken cancellationToken);
}
