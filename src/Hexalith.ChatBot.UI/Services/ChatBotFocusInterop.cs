using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Hexalith.ChatBot.UI.Services;

/// <summary>Safe focus restoration and heading-focus interop helper for governed disclosure panels.</summary>
internal static class ChatBotFocusInterop
{
    public static async ValueTask FocusElementByIdAsync(IServiceProvider services, string? elementId)
    {
        if (string.IsNullOrWhiteSpace(elementId) ||
            services.GetService<IJSRuntime>() is not { } jsRuntime)
        {
            return;
        }

        try
        {
            await jsRuntime.InvokeVoidAsync("HexalithChatBot.focusElementById", elementId).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException or TaskCanceledException)
        {
            // Prerender or disconnected circuit; focus remains safely controlled on interactive render.
        }
    }
}
