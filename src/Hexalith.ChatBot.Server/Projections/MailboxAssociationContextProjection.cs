using System.Diagnostics;
using System.Text.Json;

using Hexalith.EventStore.Client.Attributes;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.DomainService;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Maintains the isolated mailbox association point projection and prepares EventStore rebuild writes.</summary>
[EventStoreDomain(MailboxAssociationProjectionBinding.Domain)]
internal sealed class MailboxAssociationContextProjection(
    MailboxAssociationProjectionBindings bindings,
    MailboxAssociationSourceReader source,
    IMailboxAssociationChangePublisher changePublisher,
    MailboxAssociationProjectionDiagnostics diagnostics,
    IReadModelStore? store = null) : IAsyncDomainProjectionRebuildHandler
{
    /// <summary>The EventStore projection name, also used to enroll the named rebuild.</summary>
    public const string Name = "mailbox-association-context";

    /// <inheritdoc/>
    public string Domain => MailboxAssociationProjectionBinding.Domain;

    /// <inheritdoc/>
    public string ProjectionType => Name;

    /// <inheritdoc/>
    public bool OrdinaryDeliveryEnabled => store is not null && bindings.All.Any();

    /// <inheritdoc/>
    public DomainProjectionRebuildSemantics RebuildSemantics => DomainProjectionRebuildSemantics.FullReplay;

    /// <inheritdoc/>
    public Task<DomainProjectionHandlerResult> ProjectAsync(ProjectionRequest request, string dispatchId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(dispatchId);
        if (request.Domain != Domain || string.IsNullOrWhiteSpace(request.TenantId) || request.Events is null ||
            request.Events.Any(static item => item is null || string.IsNullOrWhiteSpace(item.EventTypeName)))
        {
            return Task.FromResult(DomainProjectionHandlerResult.Failed("invalid-projection-scope"));
        }

        MailboxAssociationProjectionBinding? binding = bindings.Find(request.TenantId);
        ProjectionEventDto[] captures = [.. request.Events.Where(static item => MailboxAssociationContextFold.IsCapture(item.EventTypeName))];
        if (binding is null || captures.Length == 0) { return Task.FromResult(DomainProjectionHandlerResult.AlreadyCompleted()); }
        if (!MailboxAssociationProjectionBinding.IsIntakeId(request.AggregateId) || captures.GroupBy(static item => item.SequenceNumber).Any(static group => group.Count() > 1))
        {
            return Task.FromResult(DomainProjectionHandlerResult.Failed("invalid-capture-scope"));
        }

        ProjectionEventDto delivered = captures.MinBy(static item => item.SequenceNumber)!;
        return ProjectVerifiedAsync(binding, request.AggregateId, delivered.SequenceNumber, delivered.CorrelationId, token =>
        {
            foreach (ProjectionEventDto capture in captures)
            {
                _ = MailboxAssociationContextFold.Normalize(binding.TenantId, request.AggregateId, capture);
            }

            return source.VerifyDeliveryAsync(binding.TenantId, request.AggregateId, captures, token);
        }, cancellationToken);
    }

    /// <summary>Projects a typed SDK callback only after matching the delivered raw fingerprint against EventStore.</summary>
    public Task<DomainProjectionHandlerResult> ProjectSubscribedAsync(EventStoreDomainEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Domain != Domain || string.IsNullOrWhiteSpace(context.TenantId) || bindings.Find(context.TenantId) is not { } binding ||
            !MailboxAssociationProjectionBinding.IsIntakeId(context.AggregateId) || context.SequenceNumber <= 0 ||
            context.EventType is null || !MailboxAssociationContextFold.IsCapture(context.EventType) ||
            context.PayloadFingerprint is not { Length: 64 })
        {
            return Task.FromResult(DomainProjectionHandlerResult.Failed("invalid-capture-scope"));
        }

        return ProjectVerifiedAsync(binding, context.AggregateId, context.SequenceNumber, context.CorrelationId,
            token => source.VerifyDeliveryAsync(context, token), cancellationToken);
    }

    private async Task<DomainProjectionHandlerResult> ProjectVerifiedAsync(MailboxAssociationProjectionBinding binding, string intakeId,
        long sequenceNumber, string correlationId,
        Func<CancellationToken, Task<(MailboxAssociationContextView? Capture, bool ConflictingDelivery)>> verify,
        CancellationToken cancellationToken)
    {
        if (store is null) { return DomainProjectionHandlerResult.Retryable("projection-store-read-unavailable"); }
        using Activity? trace = diagnostics.Start("mailbox-association-context.delivery", correlationId);
        MailboxAssociationContextView candidate;
        try
        {
            (MailboxAssociationContextView? capture, bool conflictingDelivery) = await verify(cancellationToken).ConfigureAwait(false);
            if (conflictingDelivery) { return Reject("capture-conflict"); }
            if (capture is null) { return Retry("source-unavailable"); }
            // Even when a later committed duplicate arrives first, the immutable first capture always wins.
            candidate = capture;
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or ArgumentException)
        {
            return Reject("invalid-capture-evidence");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return Retry("source-unavailable");
        }

        string key = binding.Key(intakeId);
        for (int attempt = 0; attempt < ReadModelWritePolicy.DefaultMaxAttempts; attempt++)
        {
            ReadModelEntry<MailboxAssociationContextView> entry;
            try
            {
                entry = await store.GetAsync<MailboxAssociationContextView>(binding.StoreName, key, cancellationToken).ConfigureAwait(false);
                if (entry.Value is { } prior)
                {
                    if (prior.TenantId != candidate.TenantId || prior.IntakeId != candidate.IntakeId || string.IsNullOrEmpty(entry.ETag)) { return Reject("store-scope-mismatch"); }
                    if (prior == candidate || prior.SourceVersion > candidate.SourceVersion) { return DomainProjectionHandlerResult.AlreadyCompleted(); }
                    if (prior.SourceVersion == candidate.SourceVersion) { return Reject("capture-conflict"); }
                }

                // A failed CAS reloads. A visible pending marker must not be replaced with a former visible value.
                ReadModelEntry<MailboxAssociationContextView> compacted = await store.GetCompactedAsync<MailboxAssociationContextView>(binding.StoreName, key, cancellationToken).ConfigureAwait(false);
                if (compacted != entry) { continue; }
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                return Retry("projection-store-read-unavailable");
            }

            try
            {
                if (await store.TrySaveAsync(binding.StoreName, key, candidate, entry.ETag ?? string.Empty, cancellationToken).ConfigureAwait(false))
                {
                    await SignalAsync(candidate, trace, cancellationToken).ConfigureAwait(false);
                    return DomainProjectionHandlerResult.Completed();
                }
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                return DomainProjectionHandlerResult.Indeterminate(Record("unavailable", "projection-store-write-indeterminate"));
            }
        }

        return Retry("projection-concurrency");

        DomainProjectionHandlerResult Retry(string reason)
            => DomainProjectionHandlerResult.Retryable(Record("unavailable", reason));

        DomainProjectionHandlerResult Reject(string reason)
            => DomainProjectionHandlerResult.Failed(Record("rejected", reason));

        string Record(string state, string reason)
        {
            diagnostics.Failure(trace, state, reason, sequenceNumber, correlationId);
            return reason;
        }
    }

    /// <inheritdoc/>
    public async Task<DomainProjectionRebuildPlan> PrepareRebuildAsync(ProjectionRequest request, string operationId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        if (store is null || request.Domain != Domain || string.IsNullOrWhiteSpace(request.TenantId) || bindings.Find(request.TenantId) is not { } binding ||
            !MailboxAssociationProjectionBinding.IsIntakeId(request.AggregateId) || request.Events is not { Length: > 0 } ||
            request.RebuildSourceErased || request.RebuildSourceHeadSequence != request.Events.Length ||
            request.Events.Where(static (item, index) => item is null || item.SequenceNumber != index + 1 || string.IsNullOrWhiteSpace(item.EventTypeName)).Any())
        {
            throw new DomainProjectionRebuildRejectedException("invalid-replay-scope");
        }

        using Activity? trace = diagnostics.Start("mailbox-association-context.rebuild", null);
        MailboxAssociationContextView? rebuilt = null;
        try
        {
            rebuilt = MailboxAssociationContextFold.FirstCapture(request);
            if (rebuilt is null || !await source.IsExactReplayAsync(request, cancellationToken).ConfigureAwait(false))
            {
                throw new DomainProjectionRebuildRejectedException("replay-source-unverified");
            }

            string key = binding.Key(request.AggregateId);
            ReadModelEntry<MailboxAssociationContextView> entry = await store.GetCompactedAsync<MailboxAssociationContextView>(binding.StoreName, key, cancellationToken).ConfigureAwait(false);
            if (entry.Value is { } prior && (prior.TenantId != rebuilt.TenantId || prior.IntakeId != rebuilt.IntakeId ||
                string.IsNullOrEmpty(entry.ETag) || prior.SourceVersion > rebuilt.SourceVersion ||
                (prior.SourceVersion == rebuilt.SourceVersion && prior != rebuilt)))
            {
                throw new DomainProjectionRebuildRejectedException("replay-version-conflict");
            }

            return new(binding.StoreName, [ReadModelBatchOperation.Write(key, rebuilt,
                string.IsNullOrEmpty(entry.ETag) ? ReadModelBatchConcurrency.CreateOnly : ReadModelBatchConcurrency.Match(entry.ETag))]);
        }
        catch (DomainProjectionRebuildRejectedException exception)
        {
            diagnostics.Failure(trace, "rejected", exception.ReasonCode, rebuilt?.SourceVersion, rebuilt?.CorrelationId);
            throw;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            diagnostics.Failure(trace, "unavailable", "replay-unmeasurable", rebuilt?.SourceVersion, rebuilt?.CorrelationId);
            throw new DomainProjectionRebuildRejectedException("replay-unmeasurable");
        }
    }

    private async Task SignalAsync(MailboxAssociationContextView row, Activity? trace, CancellationToken cancellationToken)
    {
        try
        {
            await changePublisher.PublishChangedAsync(row.TenantId, row.SourceVersion, row.CorrelationId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A transient delivery failure cannot unwind an effective commit or make the duplicate notify.
            diagnostics.Failure(trace, "current", "notification-unavailable", row.SourceVersion, row.CorrelationId);
        }
    }
}
