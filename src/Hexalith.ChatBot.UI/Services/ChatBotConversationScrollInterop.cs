using Microsoft.JSInterop;

namespace Hexalith.ChatBot.UI.Services;

/// <summary>Reads bounded scroll-position metadata from the browser without exposing JS errors to Blazor circuits.</summary>
internal static class ChatBotConversationScrollInterop
{
    /// <summary>Returns <see langword="true"/> when the conversation viewport is scrolled past <paramref name="thresholdPx"/>.</summary>
    /// <param name="jsRuntime">Optional JS runtime from the active circuit.</param>
    /// <param name="thresholdPx">Vertical scroll threshold in CSS pixels.</param>
    /// <returns><see langword="true"/> when the reader has scrolled away from the top.</returns>
    public static async Task<bool> IsScrolledPastThresholdAsync(IJSRuntime? jsRuntime, int thresholdPx = 48)
    {
        if (jsRuntime is null)
        {
            return false;
        }

        try
        {
            return await jsRuntime
                .InvokeAsync<bool>("HexalithChatBot.isConversationScrolled", thresholdPx)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or ObjectDisposedException or TaskCanceledException)
        {
            return false;
        }
    }
}
