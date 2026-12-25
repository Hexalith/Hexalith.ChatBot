namespace Hexalith.ChatBot.Server.Audit;

internal sealed class InMemoryOperatorAlertSink : IOperatorAlertSink
{
    private readonly Lock _gate = new();
    private readonly List<OperatorAlert> _alerts = [];

    public IReadOnlyList<OperatorAlert> Alerts
    {
        get
        {
            lock (_gate)
            {
                return [.. _alerts];
            }
        }
    }

    public ValueTask EmitAsync(OperatorAlert alert, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(alert);
        lock (_gate)
        {
            const string prefix = "correction-propagation-p2:";
            if (alert.Kind == OperatorAlertKind.CorrectionDelayed && alert.FirstBreakLocator is { } locator &&
                locator.StartsWith(prefix, StringComparison.Ordinal) && locator.Length == prefix.Length + 64 &&
                _alerts.Any(existing => existing.Kind == alert.Kind && existing.TenantId == alert.TenantId &&
                    existing.FirstBreakLocator == locator))
            {
                return ValueTask.CompletedTask;
            }
            _alerts.Add(alert);
        }

        return ValueTask.CompletedTask;
    }
}
