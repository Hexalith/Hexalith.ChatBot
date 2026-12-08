using Hexalith.ChatBot.Server.Projections;

namespace Hexalith.ChatBot.Server.Tests.Projections;

internal sealed class MailboxAssociationProjectionTestPublisher : IMailboxAssociationChangePublisher
{
    private int _count;
    public int Count => Volatile.Read(ref _count);
    public bool Fail { get; set; }
    public Task PublishChangedAsync(string tenantId, long sourceVersion, string correlationId, CancellationToken cancellationToken = default)
    {
        _ = Interlocked.Increment(ref _count);
        return Fail ? Task.FromException(new IOException("mail-secret@example.invalid")) : Task.CompletedTask;
    }
}
