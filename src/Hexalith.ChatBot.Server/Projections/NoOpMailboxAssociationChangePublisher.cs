namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Leaves the advisory transport off when the host has not configured projection notifications.</summary>
internal sealed class NoOpMailboxAssociationChangePublisher : IMailboxAssociationChangePublisher
{
    /// <inheritdoc />
    public Task PublishChangedAsync(string tenantId, long sourceVersion, string correlationId, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
