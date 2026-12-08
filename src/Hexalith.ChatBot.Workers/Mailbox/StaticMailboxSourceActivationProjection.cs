using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// Static/in-memory implementation of <see cref="IMailboxSourceActivationProjection"/> supporting both single-state
/// and per-(tenant, mailbox) isolated activation projections.
/// </summary>
public sealed class StaticMailboxSourceActivationProjection : IMailboxSourceActivationProjection
{
    private readonly (MailboxSourceActivationState State, string? ReasonCode)? _defaultEntry;
    private readonly IReadOnlyDictionary<(string TenantId, string MailboxId), (MailboxSourceActivationState State, string? ReasonCode)>? _bySource;

    /// <summary>Initializes a projection returning the same optional activation state for every mailbox source.</summary>
    /// <param name="state">Optional activation state override.</param>
    /// <param name="reasonCode">Optional bounded safe reason code.</param>
    public StaticMailboxSourceActivationProjection(
        MailboxSourceActivationState? state = null,
        string? reasonCode = null)
    {
        _defaultEntry = state is { } resolved ? (resolved, reasonCode) : null;
    }

    /// <summary>Initializes a projection keyed independently by <c>(tenantId, mailboxSourceRef)</c>.</summary>
    /// <param name="bySource">Per-source activation entries.</param>
    /// <param name="fallbackState">Optional fallback state for unlisted sources.</param>
    /// <param name="fallbackReasonCode">Optional fallback reason code for unlisted sources.</param>
    public StaticMailboxSourceActivationProjection(
        IReadOnlyDictionary<(string TenantId, string MailboxId), (MailboxSourceActivationState State, string? ReasonCode)> bySource,
        MailboxSourceActivationState? fallbackState = null,
        string? fallbackReasonCode = null)
    {
        ArgumentNullException.ThrowIfNull(bySource);
        _bySource = bySource;
        _defaultEntry = fallbackState is { } resolved ? (resolved, fallbackReasonCode) : null;
    }

    /// <inheritdoc />
    public ValueTask<(MailboxSourceActivationState State, string? ReasonCode)?> GetActivationStateAsync(
        string tenantId,
        string mailboxSourceRef,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_bySource is not null &&
            _bySource.TryGetValue((tenantId, mailboxSourceRef), out (MailboxSourceActivationState State, string? ReasonCode) entry))
        {
            return ValueTask.FromResult<(MailboxSourceActivationState State, string? ReasonCode)?>(entry);
        }

        return ValueTask.FromResult(_defaultEntry);
    }
}
