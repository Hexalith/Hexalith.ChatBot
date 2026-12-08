using System.Collections.Concurrent;

using Hexalith.ChatBot.Server.Projections;

using Microsoft.Extensions.Logging;

namespace Hexalith.ChatBot.Server.Tests.Projections;

internal sealed class MailboxAssociationProjectionTestLogger : ILogger<MailboxAssociationProjectionDiagnostics>
{
    public ConcurrentQueue<string> Entries { get; } = new();
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Entries.Enqueue(formatter(state, exception) + exception?.ToString());
}
