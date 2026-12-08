using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// Read-side projection providing per-source governed activation posture and bounded degradation/blocking reason code.
/// </summary>
public interface IMailboxSourceActivationProjection
{
    /// <summary>
    /// Resolves the projected activation state and optional safe reason code for one governed mailbox source,
    /// or <see langword="null"/> when no activation override is recorded.
    /// </summary>
    /// <param name="tenantId">The bound tenant identifier.</param>
    /// <param name="mailboxSourceRef">The governed mailbox identifier.</param>
    /// <param name="cancellationToken">Cancels the asynchronous operation.</param>
    /// <returns>The projected activation state and optional reason code, or <see langword="null"/>.</returns>
    ValueTask<(MailboxSourceActivationState State, string? ReasonCode)?> GetActivationStateAsync(
        string tenantId,
        string mailboxSourceRef,
        CancellationToken cancellationToken);
}
