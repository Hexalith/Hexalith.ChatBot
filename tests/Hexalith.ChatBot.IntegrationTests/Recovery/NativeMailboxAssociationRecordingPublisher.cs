using Hexalith.ChatBot.Server.Projections;

using Shouldly;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

internal sealed class NativeMailboxAssociationRecordingPublisher(string tenant, string correlation) : IMailboxAssociationChangePublisher
{
    private readonly TaskCompletionSource _delivered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _count;
    public int Count => Volatile.Read(ref _count);
    public Task Delivered => _delivered.Task;
    public Task PublishChangedAsync(string tenantId, long sourceVersion, string correlationId, CancellationToken cancellationToken = default)
    {
        tenantId.ShouldBe(tenant);
        sourceVersion.ShouldBe(2);
        correlationId.ShouldBe(correlation);
        _ = Interlocked.Increment(ref _count);
        _delivered.TrySetResult();
        return Task.CompletedTask;
    }
}
