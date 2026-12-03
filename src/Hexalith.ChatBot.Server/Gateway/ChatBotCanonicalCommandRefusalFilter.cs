using Hexalith.EventStore.Client.Gateway;

using Microsoft.Extensions.Http;

namespace Hexalith.ChatBot.Server.Gateway;

/// <summary>Installs the local command refusal outside the named gateway client's shared read resilience.</summary>
internal sealed class ChatBotCanonicalCommandRefusalFilter : IHttpMessageHandlerBuilderFilter
{
    /// <inheritdoc/>
    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return builder =>
        {
            next(builder);
            if (string.Equals(builder.Name, nameof(IEventStoreGatewayClient), StringComparison.Ordinal))
            {
                // Client defaults install resilience before named builder actions. Insert after the pipeline is built
                // so a local 503 cannot trip the read circuit or be preempted by it when it is already open.
                builder.AdditionalHandlers.Insert(0, builder.Services.GetRequiredService<ChatBotCanonicalCommandRefusalHandler>());
            }
        };
    }
}
