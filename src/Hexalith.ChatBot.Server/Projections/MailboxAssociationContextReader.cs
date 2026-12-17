using System.Diagnostics;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.EventStore.Client.Projections;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Compares a gated read model with the currently verified source capture without changing either.</summary>
internal sealed class MailboxAssociationContextReader(
    MailboxAssociationProjectionBindings bindings,
    MailboxAssociationSourceReader source,
    MailboxAssociationProjectionDiagnostics diagnostics,
    IReadModelStore? store = null)
{
    /// <summary>Returns safe status for a verified source, and a scoring input only when the exact view is current.</summary>
    public async Task<(MailboxAssociationContextStatus? Status, MailboxAssociationContextView? Current)> ReadAsync(
        string tenantId, string intakeId, string correlationId, CancellationToken cancellationToken)
    {
        var (status, current) = await ReadScoringAsync(tenantId, intakeId, correlationId, cancellationToken).ConfigureAwait(false);
        return (status, current?.Context);
    }

    /// <summary>Returns rule-matching evidence only when the exact projection is current against canonical capture.</summary>
    public async Task<(MailboxAssociationContextStatus? Status, MailboxAssociationScoringCapture? Current)> ReadScoringAsync(
        string tenantId, string intakeId, string correlationId, CancellationToken cancellationToken)
    {
        using Activity? trace = diagnostics.Start("mailbox-association-context.read", correlationId);
        MailboxAssociationScoringCapture? scoring;
        try
        {
            scoring = await source.ReadScoringCaptureAsync(tenantId, intakeId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            scoring = null;
        }

        if (scoring is null)
        {
            // Unverified and foreign locators are indistinguishable and never disclose a version.
            diagnostics.Failure(trace, "unavailable", "source-unverified", null, correlationId);
            return default;
        }

        MailboxAssociationContextView capture = scoring.Context;
        string safeCorrelation = MailboxAssociationContextFold.SafeCorrelation(correlationId);
        if (store is null || bindings.Find(tenantId) is not { } binding || capture.Status != "current")
        {
            return (Status(MailboxAssociationContextState.Unavailable, MailboxAssociationContextNextAction.ContactOperator), null);
        }

        try
        {
            string key = binding.Key(intakeId);
            MailboxAssociationContextView? persisted;
            try
            {
                // A coordinated EventStore promotion can be staged while an exact prior view is still visible.
                // Only physically complete state can be Current or supply scoring input.
                persisted = (await store.GetCompactedAsync<MailboxAssociationContextView>(binding.StoreName, key, cancellationToken).ConfigureAwait(false)).Value;
            }
            catch (InvalidOperationException) when (!cancellationToken.IsCancellationRequested)
            {
                return (Status(MailboxAssociationContextState.Rebuilding, MailboxAssociationContextNextAction.WaitForProjection), null);
            }
            if (persisted == capture)
            {
                return (Status(MailboxAssociationContextState.Current, MailboxAssociationContextNextAction.None), scoring);
            }

            if (persisted is not null && (persisted.TenantId != tenantId || persisted.IntakeId != intakeId || persisted.SourceVersion >= capture.SourceVersion))
            {
                diagnostics.Failure(trace, "unavailable", "projection-evidence-conflict", capture.SourceVersion, correlationId);
                return (Status(MailboxAssociationContextState.Unavailable, MailboxAssociationContextNextAction.ContactOperator), null);
            }

            return (Status(persisted is null ? MailboxAssociationContextState.Missing : MailboxAssociationContextState.Stale,
                MailboxAssociationContextNextAction.WaitForProjection), null);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            diagnostics.Failure(trace, "unavailable", "projection-store-unavailable", capture.SourceVersion, correlationId);
            return (Status(MailboxAssociationContextState.Unavailable, MailboxAssociationContextNextAction.RetryStatus), null);
        }

        MailboxAssociationContextStatus Status(MailboxAssociationContextState state, MailboxAssociationContextNextAction nextAction)
            => new(state, capture.SourceVersion, safeCorrelation, nextAction);
    }
}
