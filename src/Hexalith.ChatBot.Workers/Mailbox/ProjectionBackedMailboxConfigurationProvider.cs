using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Workers.Mailbox;

public sealed class ProjectionBackedMailboxConfigurationProvider(
    IMailboxConfigurationProvider configuredProvider,
    IMailboxSourceControlProjection controlProjection,
    IMailboxSourceRateLimitProjection rateLimitProjection,
    IMailboxSourceActivationProjection? activationProjection = null) : IMailboxConfigurationProvider
{
    public async ValueTask<ControlledMailboxPattern?> ResolvePatternAsync(
        string tenantId,
        string notificationMailboxId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(notificationMailboxId);

        ControlledMailboxPattern? configured = await configuredProvider
            .ResolvePatternAsync(tenantId, notificationMailboxId, cancellationToken)
            .ConfigureAwait(false);
        if (configured is null)
        {
            return null;
        }

        MailboxSourceControlState controlState = await controlProjection
            .GetControlStateAsync(tenantId, configured.MailboxId, cancellationToken)
            .ConfigureAwait(false)
            ?? configured.ControlState;
        MailboxRateLimitState? rateLimit = await rateLimitProjection
            .GetRateLimitAsync(tenantId, configured.MailboxId, cancellationToken)
            .ConfigureAwait(false)
            ?? configured.RateLimit;

        MailboxSourceActivationState activationState = configured.ActivationState;
        string? degradationReasonCode = configured.DegradationReasonCode;
        if (activationProjection is not null)
        {
            (MailboxSourceActivationState State, string? ReasonCode)? projectedActivation = await activationProjection
                .GetActivationStateAsync(tenantId, configured.MailboxId, cancellationToken)
                .ConfigureAwait(false);
            if (projectedActivation is { } resolved)
            {
                activationState = resolved.State;
                degradationReasonCode = resolved.ReasonCode;
            }
        }

        return configured with
        {
            ControlState = controlState,
            RateLimit = rateLimit,
            ActivationState = activationState,
            DegradationReasonCode = degradationReasonCode,
        };
    }
}
