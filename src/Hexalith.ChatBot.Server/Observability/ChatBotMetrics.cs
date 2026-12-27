using System.Diagnostics.Metrics;

using Hexalith.ChatBot.Server.Projections;

namespace Hexalith.ChatBot.Server.Observability;

/// <summary>
/// The single dedicated ChatBot OpenTelemetry meter and the FR94 operational instruments (Story 8.2). It owns the
/// always-on <see cref="Meter"/> (named <see cref="MeterName"/>, registered on the MeterProvider via
/// <c>AddMeter</c>) and records:
/// <list type="bullet">
///   <item>four duration histograms (ingestion / association / approval / command-execution latency, milliseconds) so percentile distributions are derivable (NFR28);</item>
///   <item>two counters (retry exhaustion, duplicate suppression);</item>
///   <item>an observable gauge for the coarse audit-projection lag, derived read-only from <see cref="AuditProjectionLagEvaluator"/>;</item>
///   <item>a gap-detection meta-counter (<c>chatbot.telemetry.emission_failures</c>) that increments whenever an emission is swallowed.</item>
/// </list>
/// Every emission is exception-isolated: a failing instrument/listener/exporter can never throw into the operation
/// path (AC5); the swallowed failure is itself observable through the meta-counter (AC6). The only dimensions ever
/// attached are the bounded, low-cardinality <c>tenant</c> and <c>operation-class</c> tags (plus a stable
/// <c>reason</c> on the meta-counter) — never payloads, ids, correlation, or any high-cardinality/secret value (AC3/AC4).
/// </summary>
internal sealed class ChatBotMetrics : IChatBotMetrics, IDisposable
{
    public const string MeterName = "Hexalith.ChatBot";

    public const string IngestionLatencyInstrumentName = "chatbot.ingestion.latency";
    public const string AssociationLatencyInstrumentName = "chatbot.association.latency";
    public const string ApprovalLatencyInstrumentName = "chatbot.approval.latency";
    public const string CommandExecutionLatencyInstrumentName = "chatbot.command.execution.latency";
    public const string RetryExhaustedInstrumentName = "chatbot.retry.exhausted";
    public const string DuplicateSuppressedInstrumentName = "chatbot.duplicate.suppressed";
    public const string WorkflowLifecycleInstrumentName = "chatbot.workflow.lifecycle";
    public const string AuditProjectionLagInstrumentName = "chatbot.audit.projection.lag";

    // Story 9.2 (NFR50a): the per-tenant audit-completeness fraction (reconstructable ÷ total over a rolling 7-day
    // window). Derived read-only at collection time from IAuditCompletenessSource; emits no measurement when the
    // fraction is Unknown (fail-safe), never a fabricated 1.0.
    public const string AuditCompletenessInstrumentName = "chatbot.audit.completeness";
    public const string EmissionFailuresInstrumentName = "chatbot.telemetry.emission_failures";

    public const string TenantTagName = "tenant";
    public const string OperationClassTagName = "operation-class";
    public const string StatusTagName = "status";
    public const string ReasonTagName = "reason";

    private const string LatencyUnit = "ms";
    private const string EventsUnit = "{events}";

    private readonly IAuditProjectionLagSource _auditProjectionLagSource;
    private readonly IAuditCompletenessSource _auditCompletenessSource;
    private readonly IRetryExhaustionAlertSource? _retryExhaustionSource;
    private readonly Meter _meter;
    internal Meter Meter => _meter;
    public const string ReviewDepth = "chatbot.review.queue.depth";
    public const string ReviewAge = "chatbot.review.queue.oldest.age";
    public const string ReviewWorkflowDepth = "chatbot.review.queue.workflow.depth";
    public const string ReviewDelay = "chatbot.review.queue.projection.delay";
    public const string ProjectConversationReadLatencyInstrumentName = "chatbot.project_conversation.read.latency";
    public const string ProjectConversationProjectionLagInstrumentName = "chatbot.project_conversation.projection.lag";

    private static readonly HashSet<string> AllowedProjectConversationReadStatuses = new(StringComparer.Ordinal)
    {
        "current",
        "empty",
        "stale",
        "blocked",
        "degraded",
        "denied",
    };

    private readonly Histogram<int> _reviewWorkflowDepth;
    private readonly Histogram<double> _reviewDelay;
    private readonly Histogram<int> _reviewDepth;
    private readonly Histogram<int> _reviewAge;
    private readonly Histogram<double> _projectConversationReadLatency;
    private readonly Histogram<double> _projectConversationProjectionLag;
    private readonly Histogram<double> _ingestionLatency;
    private readonly Histogram<double> _associationLatency;
    private readonly Histogram<double> _approvalLatency;
    private readonly Histogram<double> _commandExecutionLatency;
    private readonly Counter<long> _retryExhausted;
    private readonly Counter<long> _duplicateSuppressed;
    private readonly Counter<long> _workflowLifecycle;
    private readonly Counter<long> _emissionFailures;

    public ChatBotMetrics(
        IAuditProjectionLagSource auditProjectionLagSource,
        IRetryExhaustionAlertSource? retryExhaustionSource = null,
        IAuditCompletenessSource? auditCompletenessSource = null)
    {
        _auditProjectionLagSource = auditProjectionLagSource ?? throw new ArgumentNullException(nameof(auditProjectionLagSource));
        _retryExhaustionSource = retryExhaustionSource;

        // Story 9.2: the completeness gauge source is an optional injected dependency (DI supplies the registered
        // source; existing call-sites that predate the gauge coalesce to the fail-safe Unavailable feed, which emits
        // no fabricated fraction), mirroring how the Story 8.4 retry-exhaustion source is wired as an optional param.
        _auditCompletenessSource = auditCompletenessSource ?? new UnavailableAuditCompletenessSource();
        _meter = new Meter(MeterName);

        _reviewDepth = _meter.CreateHistogram<int>(ReviewDepth, "{items}");
        _reviewAge = _meter.CreateHistogram<int>(ReviewAge, "s");
        _reviewWorkflowDepth = _meter.CreateHistogram<int>(ReviewWorkflowDepth, "{items}", "Disclosed failure and retry bucket depths.");
        _reviewDelay = _meter.CreateHistogram<double>(ReviewDelay, "s", "Elapsed time from a committed event to its first completed projection checkpoint.");
        _projectConversationReadLatency = _meter.CreateHistogram<double>(ProjectConversationReadLatencyInstrumentName, LatencyUnit, "Project conversation read query latency.");
        _projectConversationProjectionLag = _meter.CreateHistogram<double>(ProjectConversationProjectionLagInstrumentName, "s", "Observed project conversation projection lag.");
        _ingestionLatency = _meter.CreateHistogram<double>(IngestionLatencyInstrumentName, LatencyUnit, "Mailbox-intake (ingestion) latency.");
        _associationLatency = _meter.CreateHistogram<double>(AssociationLatencyInstrumentName, LatencyUnit, "Association-scoring latency.");
        _approvalLatency = _meter.CreateHistogram<double>(ApprovalLatencyInstrumentName, LatencyUnit, "Approval-decision latency.");
        _commandExecutionLatency = _meter.CreateHistogram<double>(CommandExecutionLatencyInstrumentName, LatencyUnit, "Command-execution dispatch latency.");
        _retryExhausted = _meter.CreateCounter<long>(RetryExhaustedInstrumentName, EventsUnit, "Workflow items that reached the retry-exhausted terminal state.");
        _duplicateSuppressed = _meter.CreateCounter<long>(DuplicateSuppressedInstrumentName, EventsUnit, "Duplicate provider messages suppressed.");
        _workflowLifecycle = _meter.CreateCounter<long>(WorkflowLifecycleInstrumentName, EventsUnit, "Correction-propagation workflow lifecycle events.");
        _emissionFailures = _meter.CreateCounter<long>(EmissionFailuresInstrumentName, EventsUnit, "Swallowed metric-emission failures (gap-detection signal).");

        // Observable gauge: derive the coarse audit-projection lag read-only at collection time. Emits no
        // measurement when positions are unavailable (fail-safe), and swallows + gap-counts any source failure.
        _ = _meter.CreateObservableGauge(AuditProjectionLagInstrumentName, ObserveAuditProjectionLag, EventsUnit, "Coarse audit-projection lag (events behind), per tenant.");

        // Story 9.2 observable gauge: derive the per-tenant audit-completeness fraction read-only at collection time.
        // Emits no measurement when a tenant's fraction is unmeasurable (fail-safe), and swallows + gap-counts any
        // source failure. Low-cardinality tenant tag only.
        _ = _meter.CreateObservableGauge(AuditCompletenessInstrumentName, ObserveAuditCompleteness, "{fraction}", "Audit-completeness fraction (reconstructable operations), per tenant.");
    }

    public void RecordReviewQueue(string tenantId, Contracts.Enums.OperationalQueueFamily family, string state, int depth, int oldestAgeSeconds)
    {
        if (!TryResolveTenant(tenantId, ChatBotOperationClasses.Workflow, out string tenant) || !Enum.IsDefined(family)) { return; }
        var familyTag = new KeyValuePair<string, object?>("queue-family", Contracts.Enums.OperationalQueueFamilies.ToWireValue(family));
        var tenantTag = new KeyValuePair<string, object?>(TenantTagName, tenant);
        SafeEmit(ChatBotOperationClasses.Workflow, () =>
        {
            _reviewDepth.Record(depth, tenantTag, familyTag);
            _reviewAge.Record(oldestAgeSeconds, tenantTag, familyTag);
            if (state is "failed" or "retry-requested" or "retrying" or "blocked" or "retryable")
            { _reviewWorkflowDepth.Record(depth, tenantTag, familyTag, new KeyValuePair<string, object?>(StatusTagName, state)); }
        });
    }

    public void RecordReviewProjectionDelay(string tenantId, double seconds)
    {
        if (seconds < 0 || !double.IsFinite(seconds) || !TryResolveTenant(tenantId, ChatBotOperationClasses.Workflow, out string tenant)) { return; }
        SafeEmit(ChatBotOperationClasses.Workflow, () => _reviewDelay.Record(seconds, new KeyValuePair<string, object?>(TenantTagName, tenant)));
    }

    public void RecordProjectConversationReadLatency(string tenantId, double milliseconds, string status)
    {
        if (milliseconds < 0 || !double.IsFinite(milliseconds) || !TryResolveTenant(tenantId, ChatBotOperationClasses.Workflow, out string tenant))
        {
            return;
        }

        string safeStatus = AllowedProjectConversationReadStatuses.Contains(status) ? status : "unknown";
        SafeEmit(
            ChatBotOperationClasses.Workflow,
            () => _projectConversationReadLatency.Record(
                milliseconds,
                new KeyValuePair<string, object?>(TenantTagName, tenant),
                new KeyValuePair<string, object?>(StatusTagName, safeStatus)));
    }

    public void RecordProjectConversationProjectionLag(string tenantId, double seconds)
    {
        if (seconds < 0 || !double.IsFinite(seconds) || !TryResolveTenant(tenantId, ChatBotOperationClasses.Workflow, out string tenant))
        {
            return;
        }

        SafeEmit(
            ChatBotOperationClasses.Workflow,
            () => _projectConversationProjectionLag.Record(
                seconds,
                new KeyValuePair<string, object?>(TenantTagName, tenant)));
    }

    public void RecordIngestionLatency(string tenantId, double milliseconds)
        => RecordLatency(_ingestionLatency, ChatBotOperationClasses.MessageIntake, tenantId, milliseconds);

    public void RecordAssociationLatency(string tenantId, double milliseconds)
        => RecordLatency(_associationLatency, ChatBotOperationClasses.Association, tenantId, milliseconds);

    public void RecordApprovalLatency(string tenantId, double milliseconds)
        => RecordLatency(_approvalLatency, ChatBotOperationClasses.Approval, tenantId, milliseconds);

    public void RecordCommandExecutionLatency(string tenantId, double milliseconds)
        => RecordLatency(_commandExecutionLatency, ChatBotOperationClasses.CommandExecution, tenantId, milliseconds);

    public void RecordRetryExhausted(string tenantId)
    {
        RecordCount(_retryExhausted, ChatBotOperationClasses.Retry, tenantId);

        // Story 8.4: signal the in-process retry-exhaustion alert source AFTER the OTel counter increment, preserving
        // the existing ordering invariant. Non-throwing and fire-and-forget: a failing signal can never surface as an
        // exception on the metric-recording path (same exception-isolation posture as the OTel emissions).
        if (_retryExhaustionSource is null || string.IsNullOrWhiteSpace(tenantId))
        {
            return;
        }

        try
        {
            _retryExhaustionSource.Signal(tenantId);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            RecordEmissionFailure(ChatBotOperationClasses.Retry, "retry-alert-signal-threw");
        }
    }

    public void RecordDuplicateSuppressed(string tenantId)
        => RecordCount(_duplicateSuppressed, ChatBotOperationClasses.DuplicateHandling, tenantId);

    public void RecordWorkflowLifecycle(string tenantId, string status, string reason)
    {
        if (!TryResolveTenant(tenantId, ChatBotOperationClasses.Workflow, out string tenant))
        {
            return;
        }

        string safeStatus = SafeTag(status, "unknown");
        string safeReason = SafeTag(reason, "unknown");
        SafeEmit(
            ChatBotOperationClasses.Workflow,
            () => _workflowLifecycle.Add(
                1,
                new KeyValuePair<string, object?>(TenantTagName, tenant),
                new KeyValuePair<string, object?>(OperationClassTagName, ChatBotOperationClasses.Workflow),
                new KeyValuePair<string, object?>(StatusTagName, safeStatus),
                new KeyValuePair<string, object?>(ReasonTagName, safeReason)));
    }

    public void Dispose() => _meter.Dispose();

    private void RecordLatency(Histogram<double> instrument, string operationClass, string tenantId, double milliseconds)
    {
        if (!TryResolveTenant(tenantId, operationClass, out string tenant))
        {
            return;
        }

        SafeEmit(
            operationClass,
            () => instrument.Record(
                milliseconds,
                new KeyValuePair<string, object?>(TenantTagName, tenant),
                new KeyValuePair<string, object?>(OperationClassTagName, operationClass)));
    }

    private void RecordCount(Counter<long> instrument, string operationClass, string tenantId)
    {
        if (!TryResolveTenant(tenantId, operationClass, out string tenant))
        {
            return;
        }

        SafeEmit(
            operationClass,
            () => instrument.Add(
                1,
                new KeyValuePair<string, object?>(TenantTagName, tenant),
                new KeyValuePair<string, object?>(OperationClassTagName, operationClass)));
    }

    private static string SafeTag(string? value, string fallback)
        => string.IsNullOrWhiteSpace(value) || value.Length > 96 ? fallback : value;

    // A missing/blank bound tenant is never fabricated into an identity. It is an emission gap: count it on the
    // meta-counter (so the loss is observable) and skip the measurement rather than tag it with a placeholder id.
    private bool TryResolveTenant(string tenantId, string operationClass, out string tenant)
    {
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            RecordEmissionFailure(operationClass, "tenant-unavailable");
            tenant = string.Empty;
            return false;
        }

        tenant = tenantId;
        return true;
    }

    private void SafeEmit(string operationClass, Action emit)
    {
        try
        {
            emit();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            RecordEmissionFailure(operationClass, "emit-threw");
        }
    }

    // Best-effort gap signal: the meta-counter increment is itself exception-isolated so a failing exporter on the
    // meta-counter can never resurface as a thrown exception on the operation path.
    private void RecordEmissionFailure(string operationClass, string reason)
    {
        try
        {
            _emissionFailures.Add(
                1,
                new KeyValuePair<string, object?>(OperationClassTagName, operationClass),
                new KeyValuePair<string, object?>(ReasonTagName, reason));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // The loss of the loss-signal is unrecoverable here; swallow so the operation path stays unaffected.
        }
    }

    private IEnumerable<Measurement<long>> ObserveAuditProjectionLag()
    {
        IReadOnlyList<AuditProjectionLagReading> readings;
        try
        {
            readings = _auditProjectionLagSource.ReadCurrent();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            RecordEmissionFailure(ChatBotOperationClasses.AuditProjectionLag, "lag-source-threw");
            yield break;
        }

        DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
        foreach (AuditProjectionLagReading reading in readings)
        {
            if (string.IsNullOrWhiteSpace(reading.TenantId))
            {
                RecordEmissionFailure(ChatBotOperationClasses.AuditProjectionLag, "tenant-unavailable");
                continue;
            }

            AuditProjectionLagStatus status = AuditProjectionLagEvaluator.Evaluate(
                reading.LastProjectedPosition,
                reading.LatestCommittedPosition,
                reading.SnapshotUtc,
                nowUtc);

            // Fail-safe: only a trustworthy, coarse lag value is surfaced. When the evaluator yields no-data
            // (Unknown / null LagEvents) we report no measurement instead of fabricating a 0.
            if (status.LagEvents is not { } lagEvents)
            {
                continue;
            }

            yield return new Measurement<long>(
                lagEvents,
                new KeyValuePair<string, object?>(TenantTagName, reading.TenantId),
                new KeyValuePair<string, object?>(OperationClassTagName, ChatBotOperationClasses.AuditProjectionLag));
        }
    }

    private IEnumerable<Measurement<double>> ObserveAuditCompleteness()
    {
        IReadOnlyList<AuditCompletenessReading> readings;
        try
        {
            readings = _auditCompletenessSource.ReadCurrent();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            RecordEmissionFailure(ChatBotOperationClasses.AuditCompleteness, "completeness-source-threw");
            yield break;
        }

        foreach (AuditCompletenessReading reading in readings)
        {
            if (string.IsNullOrWhiteSpace(reading.TenantId))
            {
                RecordEmissionFailure(ChatBotOperationClasses.AuditCompleteness, "tenant-unavailable");
                continue;
            }

            // Fail-safe: an unmeasurable tenant (chain/projection unavailable or threw upstream) reports NO
            // measurement — never a fabricated 1.0 an operator could mistake for a measured pass.
            if (!reading.IsMeasurable)
            {
                continue;
            }

            // Low-cardinality tenant tag only (NFR42): the fraction is the measurement VALUE, never a dimension.
            yield return new Measurement<double>(
                reading.Fraction,
                new KeyValuePair<string, object?>(TenantTagName, reading.TenantId));
        }
    }
}
