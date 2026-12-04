using System.Collections.Concurrent;
using System.Diagnostics.Tracing;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Qualification;

/// <summary>Collects the private process event with the same provider selection a native observer uses.</summary>
internal sealed class PolicyRefusalQualificationListener : EventListener
{
    private readonly ConcurrentQueue<EventWrittenEventArgs> _observations = new();

    /// <summary>A snapshot of observation events, excluding EventSource's own diagnostics.</summary>
    internal EventWrittenEventArgs[] Observations => [.. _observations];

    /// <inheritdoc/>
    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        ArgumentNullException.ThrowIfNull(eventSource);
        if (eventSource.Name == "Hexalith-ChatBot-PolicyRefusalQualification")
        {
            EnableEvents(eventSource, EventLevel.Informational);
        }
    }

    /// <inheritdoc/>
    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.EventId != 0)
        {
            _observations.Enqueue(eventData);
        }
    }
}
