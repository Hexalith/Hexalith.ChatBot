using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Projections;

namespace Hexalith.ChatBot.Server.Tests.Lifecycle;

/// <summary>Commits a competing attachment outcome once, immediately before intake replay tries its conditional save.</summary>
/// <param name="inner">Shared serialized read models.</param>
/// <param name="submit">Submission through the other projection writer.</param>
internal sealed class InterleavedAttachmentReplayStore(IReadModelStore inner, Func<Task> submit) : IReadModelStore
{
    private Func<Task>? _submit = submit;

    /// <inheritdoc />
    public Task<ReadModelEntry<TValue>> GetAsync<TValue>(string storeName, string key, CancellationToken cancellationToken = default)
        where TValue : class => inner.GetAsync<TValue>(storeName, key, cancellationToken);

    /// <inheritdoc />
    public Task SaveAsync<TValue>(string storeName, string key, TValue value, CancellationToken cancellationToken = default)
        where TValue : class => inner.SaveAsync(storeName, key, value, cancellationToken);

    /// <inheritdoc />
    public async Task<bool> TrySaveAsync<TValue>(string storeName, string key, TValue value, string etag, CancellationToken cancellationToken = default)
        where TValue : class
    {
        if (value is ProjectConversationAttachmentSetView && Interlocked.Exchange(ref _submit, null) is { } submitOnce)
        {
            await submitOnce().ConfigureAwait(false);
        }

        return await inner.TrySaveAsync(storeName, key, value, etag, cancellationToken).ConfigureAwait(false);
    }
}
