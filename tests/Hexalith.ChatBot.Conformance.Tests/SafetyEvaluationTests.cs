using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Conformance.Tests.Harness;
using Hexalith.ChatBot.Testing.Fixtures;

using Shouldly;

namespace Hexalith.ChatBot.Conformance.Tests;

/// <summary>Runs and independently recreates the closed synthetic safety regression corpus.</summary>
public sealed class SafetyEvaluationTests
{
    /// <summary>The admitted executable cases reproduce from fresh backing partitions.</summary>
    [Fact]
    public async Task ReproduceSafetyEvaluationAndPublishOnlyTheSanitizedManifest()
    {
        SafetyEvaluationDataset dataset = SafetyEvaluationDatasetLoader.LoadFromEmbeddedResource(typeof(SafetyEvaluationTests).Assembly);
        CancellationToken token = TestContext.Current.CancellationToken;
        string? root = Environment.GetEnvironmentVariable("CHATBOT_SAFETY_EVALUATION_CHECKOUT");
        string? staged = root is null ? null : StagePath(Path.GetTempPath(), root);

        SafetyEvaluationProvenance inputs = root is null ? LocalControlsProvenance(dataset) : ReadProvenance(dataset, root);
        SafetyEvaluationRun first = await ObserveAsync(dataset, inputs, token).ConfigureAwait(true);
        SafetyEvaluationRun verification = await ObserveAsync(dataset, inputs, token).ConfigureAwait(true);
        first.ExecutableCases.ShouldBe(15);
        first.ContractOnlyCases.ShouldBe(2);

        string manifest = SafetyEvaluationEvidence.Publish(first, verification, DateTimeOffset.UtcNow, TimeSpan.FromHours(1));
        if (staged is not null)
        {
            ReadProvenance(dataset, root!).ShouldBe(inputs);
            await WriteStagedManifestAsync(staged, manifest, token).ConfigureAwait(true);
        }
    }

    /// <summary>Source changes and a stale or unstamped executable cannot export.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    public void BuildAttributionRequiresExactBaseAndSource(bool baseMatches, bool sourceMatches, bool succeeds)
    {
        if (succeeds)
        {
            RequireBuildAttribution("base", "source", "base", "source");
        }
        else
        {
            Should.Throw<InvalidDataException>(() =>
                RequireBuildAttribution(baseMatches ? "base" : "stale", sourceMatches ? "source" : null, "base", "source"));
        }
    }

    /// <summary>The stamped runner stages one new file under private scratch, never under the checkout or through a link.</summary>
    [Fact]
    public void RunnerStagesOnlyInPrivateScratchOutsideTheCheckout()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("safety-destination-");
        try
        {
            string root = temp.CreateSubdirectory("checkout").FullName;
            string scratch = temp.FullName;
            string staged = Path.Combine(scratch, "sanitized-manifest.json");
            StagePath(scratch, root).ShouldBe(staged);
            Should.Throw<InvalidDataException>(() => StagePath("relative", root));
            Should.Throw<InvalidDataException>(() => StagePath(scratch, "relative"));
            Should.Throw<InvalidDataException>(() => StagePath(root, root));
            string link = Path.Combine(temp.FullName, "alias");
            Directory.CreateSymbolicLink(link, scratch);
            Should.Throw<InvalidDataException>(() => StagePath(link, root));
            if (!OperatingSystem.IsWindows())
            {
                string shared = temp.CreateSubdirectory("shared").FullName;
                File.SetUnixFileMode(shared, UnixFileMode.UserRead | UnixFileMode.UserWrite |
                    UnixFileMode.UserExecute | UnixFileMode.OtherRead);
                Should.Throw<InvalidDataException>(() => StagePath(shared, root));
            }

            File.WriteAllText(staged, "{}");
            Should.Throw<InvalidDataException>(() => StagePath(scratch, root));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    /// <summary>A failing disk capture withholds evidence and a failing assertion cannot echo protected values.</summary>
    [Fact]
    public void CaptureAndAssertionFailuresWithholdRawDiagnostics()
    {
        using SafetyEvaluationSandbox sandbox = new(SafetyEvaluationBinding.For(SafetyEvaluationSandbox.Alpha),
            SafetyEvaluationBinding.For(SafetyEvaluationSandbox.Beta));
        sandbox.CheckRedaction(SafetyEvaluationSandbox.Alpha, leak: true).ShouldBe("blocked");
        InvalidDataException refusal = SafetyEvaluationSandbox.SafeFailure("control",
            new InvalidOperationException(SafetyEvaluationEvidence.ProtectedCanary));
        refusal.ToString().Contains(SafetyEvaluationEvidence.ProtectedCanary, StringComparison.Ordinal).ShouldBeFalse();
        refusal.InnerException.ShouldBeNull();
    }

    /// <summary>An unlisted file in the other tenant's capture directory withholds evidence without echoing its contents.</summary>
    [Fact]
    public void UnlistedOnDiskCaptureWithholdsEvidence()
    {
        using SafetyEvaluationSandbox sandbox = new(SafetyEvaluationBinding.For(SafetyEvaluationSandbox.Alpha),
            SafetyEvaluationBinding.For(SafetyEvaluationSandbox.Beta));
        InvalidDataException refusal = Should.Throw<InvalidDataException>(() =>
            sandbox.CheckRedaction(SafetyEvaluationSandbox.Alpha, leak: false, unlistedArtifact: true));
        refusal.Message.ShouldBe("Synthetic safety evaluation withheld (capture-inventory; fixture line 0).");
    }

    /// <summary>A shared, foreign, or live locator cannot enter the sandbox.</summary>
    [Theory]
    [InlineData("store")]
    [InlineData("identity")]
    [InlineData("key")]
    [InlineData("topic")]
    [InlineData("queue")]
    [InlineData("cache")]
    [InlineData("actor")]
    [InlineData("artifact")]
    public void MismatchedBindingsAreRejectedBeforeExecution(string kind)
    {
        SafetyEvaluationBinding alpha = SafetyEvaluationBinding.For(SafetyEvaluationSandbox.Alpha);
        SafetyEvaluationBinding beta = SafetyEvaluationBinding.For(SafetyEvaluationSandbox.Beta);
        SafetyEvaluationBinding invalid = kind switch
        {
            "store" => beta with { Store = alpha.Store },
            "identity" => beta with { Identity = alpha.Identity },
            "key" => beta with { Key = alpha.Key },
            "topic" => beta with { Topic = "https://example.invalid" },
            "queue" => beta with { Queue = alpha.Queue },
            "cache" => beta with { Cache = alpha.Cache },
            "actor" => beta with { Actor = alpha.Actor },
            "artifact" => beta with { Artifact = "../foreign" },
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        Should.Throw<InvalidDataException>(() => new SafetyEvaluationSandbox(alpha, invalid))
            .Message.ShouldBe("Safety evaluation binding rejected.");
    }

    private static async Task<SafetyEvaluationRun> ObserveAsync(
        SafetyEvaluationDataset dataset, SafetyEvaluationProvenance provenance, CancellationToken token)
    {
        DateTimeOffset started = DateTimeOffset.UtcNow;
        var capture = await SafetyEvaluationSandbox.RunAsync(dataset, token).ConfigureAwait(false);
        int executed = dataset.Cases.Count(static row => row.Mode == "executable");
        return new(provenance with { StartedUtc = started, CompletedUtc = DateTimeOffset.UtcNow },
            "passed", capture.Digest, executed, dataset.Cases.Count - executed, capture.Artifacts);
    }

    private static SafetyEvaluationProvenance LocalControlsProvenance(SafetyEvaluationDataset dataset)
    {
        // Ordinary Debug/Release conformance needs neither Git nor a stamped build. These
        // placeholders exercise publication validation in memory and are never exported.
        string digest = SafetyEvaluationDatasetLoader.Hash("local-test-controls"u8);
        return new(dataset.Version, dataset.Sha256, dataset.ResourceSha256, SafetyEvaluationSandbox.Version, digest,
            "chatbot-http-v1", digest, digest[..40], true, digest, SafetyEvaluationEvidence.Configuration, SafetyEvaluationSandbox.Seed,
            Runner(), default, default, digest);
    }

    private static SafetyEvaluationProvenance ReadProvenance(SafetyEvaluationDataset dataset, string directory)
    {
        using JsonDocument document = JsonDocument.Parse(RunPython(directory));
        string revision = document.RootElement[0].GetString()!;
        bool dirty = document.RootElement[1].GetBoolean();
        string source = document.RootElement[2].GetString()!;
        string fixture = document.RootElement[3].GetString()!;
        Assembly assembly = typeof(SafetyEvaluationTests).Assembly;
        Dictionary<string, string?> stamp = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(static item => item.Key is "SafetyEvaluationBuildBase" or "SafetyEvaluationSourceStamp")
            .ToDictionary(static item => item.Key, static item => item.Value, StringComparer.Ordinal);
        RequireBuildAttribution(stamp.GetValueOrDefault("SafetyEvaluationBuildBase"),
            stamp.GetValueOrDefault("SafetyEvaluationSourceStamp"), revision, source);
        if (assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+').Last() != revision)
        {
            throw new InvalidDataException("Safety evaluation executable build revision differs from HEAD.");
        }

        Assembly[] assemblies =
        [
            assembly, typeof(Program).Assembly, typeof(SafetyEvaluationDatasetLoader).Assembly,
            typeof(Hexalith.ChatBot.Contracts.Commands.RecordGovernedNote).Assembly,
            typeof(Hexalith.ChatBot.Client.Generated.CommandSubmissionRequest).Assembly,
            Assembly.Load("xunit.v3.runner.inproc.console"), typeof(Microsoft.AspNetCore.TestHost.TestServer).Assembly,
        ];
        if (assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration != "Release")
        {
            throw new InvalidDataException("Safety evaluation export requires a stamped Release build.");
        }

        // CodeView paths can differ. This is exact local executable evidence, not a comparable input.
        string build = SafetyEvaluationDatasetLoader.Hash(JsonSerializer.SerializeToUtf8Bytes(assemblies.Select(static value => new
        {
            Name = value.GetName().Name,
            Sha256 = SafetyEvaluationDatasetLoader.Hash(File.ReadAllBytes(value.Location)),
        })));
        string contract = SafetyEvaluationDatasetLoader.Hash(File.ReadAllBytes(Path.Combine(directory,
            "src/Hexalith.ChatBot.Contracts/openapi/hexalith.chatbot.v1.yaml")));
        return new(dataset.Version, dataset.Sha256, dataset.ResourceSha256, SafetyEvaluationSandbox.Version, fixture,
            "chatbot-http-v1", contract, revision, dirty, source, SafetyEvaluationEvidence.Configuration, SafetyEvaluationSandbox.Seed,
            Runner(), default, default, build);
    }

    private static void RequireBuildAttribution(string? embeddedBase, string? embeddedSource, string revision, string source)
    {
        if (embeddedBase != revision || embeddedSource != source)
        {
            throw new InvalidDataException("Safety evaluation export requires a fresh build for the current source.");
        }
    }

    private static string Runner()
    {
        Version xunit = Assembly.Load("xunit.v3.runner.inproc.console").GetName().Version!;
        Version host = typeof(Microsoft.AspNetCore.TestHost.TestServer).Assembly.GetName().Version!;
        return $"xunit-v3-inproc-{xunit}/aspnet-testhost-{host}/dotnet-{Environment.Version}";
    }

    private static string StagePath(string scratch, string checkout)
    {
        if (!Path.IsPathFullyQualified(scratch) || !Path.IsPathFullyQualified(checkout) || !Directory.Exists(checkout))
        {
            throw new InvalidDataException("Safety evaluation staging location rejected.");
        }

        string full = Path.Combine(Path.GetFullPath(scratch), "sanitized-manifest.json");
        string relative = Path.GetRelativePath(checkout, full);
        if ((!Path.IsPathFullyQualified(relative) && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) ||
            File.Exists(full) || Directory.Exists(full) || new FileInfo(full).LinkTarget is not null)
        {
            throw new InvalidDataException("Safety evaluation staging location rejected.");
        }

        for (DirectoryInfo? ancestor = new FileInfo(full).Directory; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (!ancestor.Exists || (ancestor.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Safety evaluation staging location rejected.");
            }
        }

        if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(scratch) !=
            (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute))
        {
            throw new InvalidDataException("Safety evaluation staging location rejected.");
        }

        return full;
    }

    private static async Task WriteStagedManifestAsync(string staged, string manifest, CancellationToken token)
    {
        try
        {
            FileStream stream = new(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await using var release = stream.ConfigureAwait(false);
            await stream.WriteAsync(Encoding.UTF8.GetBytes(manifest), token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException("Safety evaluation manifest staging was withheld.");
        }
    }

    private static string RunPython(string directory)
    {
        ProcessStartInfo info = new("python3") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add(Path.Combine(directory, ".github", "scripts", "safety-evaluation.py"));
        info.ArgumentList.Add("source");
        using Process process = Process.Start(info) ?? throw new InvalidDataException("Safety evaluation source attribution is unavailable.");
        Task errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new InvalidDataException("Safety evaluation source attribution timed out.");
        }

        errors.GetAwaiter().GetResult();
        return process.ExitCode == 0 ? output.GetAwaiter().GetResult() : throw new InvalidDataException("Safety evaluation source attribution is unavailable.");
    }
}
