using Dapr.Client;

using Hexalith.EventStore.Client.Projections;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Status;

/// <summary>Production Dapr read-model adapter over conditional serialized byte state; makes no native durability claim.</summary>
internal sealed class AtomicOperationStatusReadModelStore : IReadModelStore
{
    // The unkeyed production Dapr client uses the builder's default serializer configuration.
    private readonly ConditionalDaprStateClient _client;
    private readonly DaprReadModelStore _store;
    private int _conditionalSaveCalls;

    /// <summary>Initializes a new instance using the default production Dapr client serializer options.</summary>
    public AtomicOperationStatusReadModelStore()
    {
        using DaprClient serializerClient = new DaprClientBuilder().Build();
        _client = new ConditionalDaprStateClient(serializerClient.JsonSerializerOptions);
        _store = new DaprReadModelStore(_client);
    }

    /// <summary>Gets or sets a value indicating whether the next pair of conditional saves should race at the barrier.</summary>
    public bool RaceNextPair
    {
        get => _client.RaceNextPair;
        set => _client.RaceNextPair = value;
    }

    /// <summary>Gets the number of conditional ETag conflicts observed by the underlying state seam.</summary>
    public int ConditionalConflicts => _client.ConditionalConflicts;

    /// <summary>Gets the number of conditional save calls issued through this store.</summary>
    public int ConditionalSaveCalls => Volatile.Read(ref _conditionalSaveCalls);

    /// <summary>Returns the persisted JSON bytes for <paramref name="key"/> as stored across the serializer boundary.</summary>
    public string StoredJson(string key) => _client.StoredJson(key);

    /// <inheritdoc/>
    public Task<ReadModelEntry<TValue>> GetAsync<TValue>(string storeName, string key, CancellationToken cancellationToken = default)
        where TValue : class => _store.GetAsync<TValue>(storeName, key, cancellationToken);

    /// <inheritdoc/>
    public Task SaveAsync<TValue>(string storeName, string key, TValue value, CancellationToken cancellationToken = default)
        where TValue : class => throw new InvalidOperationException("Direct writes are forbidden.");

    /// <inheritdoc/>
    public Task<bool> TrySaveAsync<TValue>(string storeName, string key, TValue value, string etag, CancellationToken cancellationToken = default)
        where TValue : class
    {
        _ = Interlocked.Increment(ref _conditionalSaveCalls);
        return _store.TrySaveAsync(storeName, key, value, etag, cancellationToken);
    }
}
