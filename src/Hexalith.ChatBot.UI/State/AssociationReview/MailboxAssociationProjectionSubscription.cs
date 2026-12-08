using Hexalith.ChatBot.UI.State.ProjectConversation;
using Hexalith.FrontComposer.Contracts.Rendering;
using Hexalith.FrontComposer.Shell.Services.Auth;

namespace Hexalith.ChatBot.UI.State.AssociationReview;

/// <summary>Shares the FrontComposer-compatible advisory subscription across the visible association views in one circuit.</summary>
internal sealed class MailboxAssociationProjectionSubscription(
    IServiceProvider services, IUserContextAccessor userContext, ChatBotHubEndpoint endpoint) : IAsyncDisposable
{
    private ProjectConversationStreamingSubscriber? _subscription;
    private string? _tenantId;
    private string? _userId;
    private int _connecting;
    private volatile bool _disposed;

    /// <summary>Requests a typed reload without carrying state, resource identity, or a version watermark.</summary>
    public event Func<Task>? RefreshRequested;

    /// <summary>Checks that the circuit still has the authenticated context used to join.</summary>
    public bool CanRefresh
        => !_disposed && _tenantId is not null && _userId is not null
            && string.Equals(_tenantId, userContext.TenantId, StringComparison.Ordinal)
            && string.Equals(_userId, userContext.UserId, StringComparison.Ordinal);

    /// <summary>Joins the authenticated tenant's advisory group once per circuit.</summary>
    /// <returns>The join task. A disconnected advisory service leaves normal loads and retries available.</returns>
    public async Task ConnectAsync()
    {
        string? tenantId = userContext.TenantId;
        string? userId = userContext.UserId;
        if (_disposed || string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(userId)
            || endpoint.AccessTokenProvider is not { } getToken
            || services.GetService<CircuitServicesAccessor>() is not { } circuit
            || Interlocked.CompareExchange(ref _connecting, 1, 0) != 0)
        {
            return;
        }

        _tenantId = tenantId;
        _userId = userId;
        ProjectConversationStreamingSubscriber subscription = new(
            endpoint with { AccessTokenProvider = () => InCircuitAsync(circuit, () => CanRefresh ? getToken() : Task.FromResult<string?>(null)) },
            useMailboxAssociationGroup: true);
        _subscription = subscription;
        if (_disposed)
        {
            await subscription.DisposeAsync().ConfigureAwait(false);
            return;
        }

        // Requery after initial join and after reconnect to cover changes in the subscription gap.
        Func<Task> refresh = () => InCircuitAsync(circuit, RequestRefreshAsync);
        await subscription.EnsureSubscribedAsync(tenantId, refresh, refresh, refresh).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        if (Interlocked.Exchange(ref _subscription, null) is { } subscription)
        {
            await subscription.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<bool> RequestRefreshAsync()
    {
        if (RefreshRequested is { } subscribers)
        {
            foreach (Func<Task> refresh in subscribers.GetInvocationList().Cast<Func<Task>>())
            {
                if (!CanRefresh)
                {
                    break;
                }

                await refresh().ConfigureAwait(false);
            }
        }

        return CanRefresh;
    }

    private async Task<T> InCircuitAsync<T>(CircuitServicesAccessor circuit, Func<Task<T>> callback)
    {
        // A hub callback is not an inbound Blazor event. Restore only this subscription's circuit,
        // so the Shell's token relay fetches current authority for both reconnect and typed reload.
        IServiceProvider? previous = circuit.Services;
        circuit.Services = services;
        try
        {
            return await callback().ConfigureAwait(false);
        }
        finally
        {
            circuit.Services = previous;
        }
    }
}
