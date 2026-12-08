using Hexalith.FrontComposer.Contracts.Communication;

using Microsoft.AspNetCore.SignalR.Client;

namespace Hexalith.ChatBot.UI.State.ProjectConversation;

internal interface IProjectConversationHubConnection : IAsyncDisposable
{
    HubConnectionState State { get; }

    event Func<Task>? Closed;

    event Func<Task>? Reconnected;

    void RegisterChanged(string methodName, Func<string, Task> callback);

    void RegisterDetail(string methodName, Func<ProjectionChangedDetail, Task> callback)
        => throw new NotSupportedException("The legacy signal-only connection does not receive scoped detail.");

    Task StartAsync();

    Task InvokeAsync(string methodName, string tenantId);

    Task InvokeAsync(string methodName, string projectionType, string tenantId)
        => throw new NotSupportedException("The legacy signal-only connection does not join scoped detail groups.");
}
