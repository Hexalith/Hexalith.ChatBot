using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Hexalith.ChatBot.UI.E2E.Tests;

/// <summary>
/// Loads <c>CHROME_EXECUTABLE_PATH</c> from the prepared <c>TestResults/chatbot-runtime.json</c>
/// manifest when unset, keeping shared CI browser tests bound to the Playwright-installed Chromium.
/// </summary>
internal static class PlaywrightChromeInitializer
{
    [ModuleInitializer]
    [SuppressMessage(
        "Usage",
        "CA2255:The 'ModuleInitializer' attribute should not be used in libraries",
        Justification = "Test assembly applies prepared CI browser path before browser fixtures execute.")]
    internal static void Initialize()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CHROME_EXECUTABLE_PATH")))
        {
            return;
        }

        string? manifestPath = FindRuntimeManifest(AppContext.BaseDirectory);
        if (manifestPath is null)
        {
            return;
        }

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifestPath));
        if (document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty("CHROME_EXECUTABLE_PATH", out JsonElement element)
            && element.ValueKind == JsonValueKind.String)
        {
            string? value = element.GetString();
            if (!string.IsNullOrWhiteSpace(value)
                && !value.Contains('\n', StringComparison.Ordinal)
                && !value.Contains('\r', StringComparison.Ordinal))
            {
                Environment.SetEnvironmentVariable("CHROME_EXECUTABLE_PATH", value);
            }
        }
    }

    private static string? FindRuntimeManifest(string startDirectory)
    {
        DirectoryInfo? current = new(startDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Hexalith.ChatBot.slnx")))
            {
                string candidate = Path.Combine(current.FullName, "TestResults", "chatbot-runtime.json");
                return File.Exists(candidate) ? candidate : null;
            }

            current = current.Parent;
        }

        return null;
    }
}
