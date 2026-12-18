using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway.Receipts;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

internal sealed class SyntheticCommittedReceiptReader(ChatBotCommittedReceipt? receipt, bool available = true) : IChatBotCommittedReceiptReader
{
    internal List<(string? Tenant, string Actor, string Operation)> Reads { get; } = [];

    public ValueTask<ChatBotCommittedReceipt?> ReadAsync(ChatBotAuthorityPrincipal authority, string operationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Reads.Add((authority.Context.TenantId, authority.Context.SubjectId, operationId));
        return available
            ? ValueTask.FromResult(receipt?.DecisionSlotId is { } slot && slot != operationId ? null : receipt)
            : ValueTask.FromException<ChatBotCommittedReceipt?>(new IOException("protected-receipt-sentinel"));
    }
}
