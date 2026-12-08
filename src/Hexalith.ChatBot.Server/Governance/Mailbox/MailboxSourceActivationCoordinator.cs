using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Stages;

namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Coordinates governed mailbox source activation evaluation with mandatory pre-commit canonical audit recording.
/// Fails closed with <see cref="AuditFailureReasonCodes.AuditUnavailable"/> if audit durability cannot be established.
/// </summary>
internal sealed class MailboxSourceActivationCoordinator(
    MailboxSourceActivationEvaluator evaluator,
    IAuditWriter auditWriter,
    ISystemClock clock,
    IOperatorAlertSink? operatorAlertSink = null)
{
    /// <summary>
    /// Evaluates activation readiness for one governed mailbox source and writes the pre-commit canonical audit envelope.
    /// If the audit writer fails or returns an unsuccessful result, activation fails closed with <c>audit_unavailable</c>.
    /// </summary>
    /// <param name="evidence">The activation evidence for a single governed mailbox source.</param>
    /// <param name="cancellationToken">Cancels the asynchronous operation.</param>
    /// <returns>The audited activation decision, or a fail-closed <c>audit_unavailable</c> blocked decision.</returns>
    public async ValueTask<MailboxSourceActivationDecision> EvaluateAndAuditAsync(
        MailboxSourceActivationEvidence evidence,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        cancellationToken.ThrowIfCancellationRequested();

        MailboxSourceActivationDecision decision = evaluator.Evaluate(evidence);
        DateTimeOffset nowUtc = clock.UtcNow;
        AuditEnvelope envelope = AuditEnvelopeFactory.MailboxSourceActivationEvaluated(decision, evidence, nowUtc);

        AuditWriteResult auditResult;
        try
        {
            auditResult = await auditWriter.RecordPreCommitAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            auditResult = AuditWriteResult.Unavailable(AuditFailureReasonCodes.AuditUnavailable);
        }

        if (!auditResult.Succeeded)
        {
            if (operatorAlertSink is not null)
            {
                try
                {
                    await operatorAlertSink
                        .EmitAsync(
                            new OperatorAlert(
                                OperatorAlertKind.AuditUnavailable,
                                AuditFailureReasonCodes.AuditUnavailable,
                                decision.TenantId,
                                "MailboxSourceActivationEvaluated",
                                decision.CorrelationId ?? "unavailable",
                                nowUtc,
                                decision.MailboxPatternRef),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    // Alert sink failures never soften the fail-closed AuditUnavailable outcome.
                }
            }

            return decision with
            {
                State = MailboxSourceActivationState.Blocked,
                ReasonCode = AuditFailureReasonCodes.AuditUnavailable,
                OwnerRole = "operations-admin",
                NextSafeAction = "remediate_audit_writer",
                CanActivateProduction = false,
                CanPersistTenantMaterial = false,
                CanClaimReadiness = false,
                AuditRecorded = false,
            };
        }

        return decision with { AuditRecorded = true };
    }
}
