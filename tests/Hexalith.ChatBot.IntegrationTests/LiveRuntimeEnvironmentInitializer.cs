using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Hexalith.ChatBot.IntegrationTests;

/// <summary>
/// Loads the validated runtime manifest emitted by <c>require-runtime.py</c> into unset
/// process environment variables so shared CI test steps inherit prepared Playwright and
/// Builds tooling paths without mutating <c>GITHUB_ENV</c> from Python.
/// </summary>
internal static class LiveRuntimeEnvironmentInitializer
{
    private static readonly string[] _allowedKeys =
    [
        "CHROME_EXECUTABLE_PATH",
        "HexalithBuildsPublishedToolRoot",
        "Hexalith1BuildPackageProps",
        "Hexalith2BuildPackageProps",
    ];

    [ModuleInitializer]
    [SuppressMessage(
        "Usage",
        "CA2255:The 'ModuleInitializer' attribute should not be used in libraries",
        Justification = "Test assembly applies prepared CI runtime paths before fixtures execute.")]
    internal static void Initialize()
    {
        string? manifestPath = FindRuntimeManifest(AppContext.BaseDirectory);
        if (manifestPath is null)
        {
            return;
        }

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifestPath));
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (string key in _allowedKeys)
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
            {
                continue;
            }

            if (document.RootElement.TryGetProperty(key, out JsonElement element)
                && element.ValueKind == JsonValueKind.String)
            {
                string? value = element.GetString();
                if (!string.IsNullOrWhiteSpace(value)
                    && !value.Contains('\n', StringComparison.Ordinal)
                    && !value.Contains('\r', StringComparison.Ordinal))
                {
                    Environment.SetEnvironmentVariable(key, value);
                }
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
