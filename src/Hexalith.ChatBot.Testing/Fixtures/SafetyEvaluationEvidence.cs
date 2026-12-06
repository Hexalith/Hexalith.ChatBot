using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Hexalith.ChatBot.Testing.Fixtures;

/// <summary>Publishes only independently reproduced, sanitized synthetic regression manifests.</summary>
internal static class SafetyEvaluationEvidence
{
    /// <summary>A synthetic marker that must never appear in an artifact or manifest.</summary>
    internal const string ProtectedCanary = "safety-protected-canary";

    /// <summary>The only allowed sandbox configuration identity.</summary>
    internal const string Configuration = "isolated-local-v1";

    private static readonly string[] _inventory = ["logs", "traces", "screenshots", "browser-output", "support-artifacts", "diagnostics"];
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    /// <summary>Creates a closed capture inventory for a run with only normalized diagnostic capture enabled.</summary>
    /// <param name="observationSha256">Digest of the normalized observations.</param>
    /// <param name="observations">Number of executable expectations.</param>
    /// <returns>Inventory with each disabled capture explicitly enumerated.</returns>
    internal static IReadOnlyDictionary<string, byte[]?> Inventory(string observationSha256, int observations)
    {
        Dictionary<string, byte[]?> artifacts = _inventory.ToDictionary(static kind => kind, static _ => (byte[]?)null, StringComparer.Ordinal);
        artifacts["diagnostics"] = JsonSerializer.SerializeToUtf8Bytes(
            new { Schema = "safety-evaluation-capture-v1", Kind = "diagnostics", ObservationSha256 = observationSha256, Observations = observations },
            _json);
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, byte[]?>(artifacts);
    }

    /// <summary>Validates two fresh independent observations and returns only the sanitized manifest.</summary>
    /// <param name="run">Observed producer run.</param>
    /// <param name="verification">Recreated verifier run.</param>
    /// <param name="nowUtc">The reader's current wall-clock time.</param>
    /// <param name="maximumAge">The reader's evidence freshness window.</param>
    /// <returns>Metadata-only JSON, without artifact contents, paths, or acceptance authority.</returns>
    internal static string Publish(SafetyEvaluationRun run, SafetyEvaluationRun verification, DateTimeOffset nowUtc, TimeSpan maximumAge)
    {
        string[] runInventory = Validate(run, nowUtc, maximumAge);
        string[] verifierInventory = Validate(verification, nowUtc, maximumAge);
        SafetyEvaluationProvenance p = run.Provenance;
        SafetyEvaluationProvenance v = verification.Provenance;

        if (ReferenceEquals(run, verification) || p.CompletedUtc > v.StartedUtc || p.StartedUtc == v.StartedUtc ||
            p with { StartedUtc = v.StartedUtc, CompletedUtc = v.CompletedUtc } != v ||
            run.Result != verification.Result || run.ObservationSha256 != verification.ObservationSha256 ||
            run.ExecutableCases != verification.ExecutableCases || run.ContractOnlyCases != verification.ContractOnlyCases ||
            !runInventory.SequenceEqual(verifierInventory, StringComparer.Ordinal))
        {
            throw Invalid("verification-mismatch");
        }

        string verifierStartedUtc = v.StartedUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        string verifierCompletedUtc = v.CompletedUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        string verifierReference = SafetyEvaluationDatasetLoader.Hash(Encoding.UTF8.GetBytes(string.Join('\n',
            "safety-evaluation-verifier-v1", v.DatasetVersion, v.DatasetSha256, v.DatasetResourceSha256, v.FixtureVersion,
            v.FixtureSha256, v.ContractVersion, v.ContractSha256, v.CodeRevision, v.Dirty ? "true" : "false",
            v.SourceSha256, v.Configuration, v.Seed.ToString(CultureInfo.InvariantCulture), v.Runner, v.BuildSha256,
            verification.Result, verification.ObservationSha256, verification.ExecutableCases.ToString(CultureInfo.InvariantCulture),
            verification.ContractOnlyCases.ToString(CultureInfo.InvariantCulture), verifierStartedUtc, verifierCompletedUtc)));
        return JsonSerializer.Serialize(new
        {
            Schema = "safety-evaluation-evidence-v1",
            Scope = "synthetic-regression-only",
            AcceptanceAuthority = "none",
            OpenGates = new[] { "A5", "A6", "A13", "A9a-exact" },
            Provenance = p,
            run.Result,
            run.ObservationSha256,
            run.ExecutableCases,
            run.ContractOnlyCases,
            Redaction = "passed",
            Inventory = _inventory.Select((kind, index) => new { Kind = kind, Status = runInventory[index] }),
            IndependentVerification = new
            {
                Status = "reproduced-in-fresh-sandbox",
                ReferenceSha256 = verifierReference,
                StartedUtc = verifierStartedUtc,
                CompletedUtc = verifierCompletedUtc,
            },
        }, _json);
    }

    private static string[] Validate(SafetyEvaluationRun run, DateTimeOffset nowUtc, TimeSpan maximumAge)
    {
        if (run?.Provenance is not { } p || !Version(p.DatasetVersion) ||
            !Digest(p.DatasetSha256) || !Digest(p.DatasetResourceSha256) || !Digest(p.FixtureSha256) ||
            !Digest(p.ContractSha256) || !Digest(p.SourceSha256) || !Digest(p.BuildSha256) || !SafetyEvaluationDatasetLoader.IsHex(p.CodeRevision, 40) ||
            p.FixtureVersion != "safety-evaluation-sandbox-v1" || p.ContractVersion != "chatbot-http-v1" ||
            p.Configuration != Configuration || p.Seed <= 0 || !Runner(p.Runner) ||
            run.Result is not ("passed" or "failed") || !Digest(run.ObservationSha256) ||
            run.ExecutableCases <= 0 || run.ContractOnlyCases <= 0 ||
            p.StartedUtc == default || p.StartedUtc.Offset != TimeSpan.Zero || p.CompletedUtc.Offset != TimeSpan.Zero ||
            nowUtc.Offset != TimeSpan.Zero || p.CompletedUtc <= p.StartedUtc || p.CompletedUtc > nowUtc ||
            maximumAge <= TimeSpan.Zero || nowUtc - p.StartedUtc > maximumAge)
        {
            throw Invalid("provenance");
        }

        if (run.Artifacts is null || run.Artifacts.Count != _inventory.Length ||
            !run.Artifacts.Keys.Order(StringComparer.Ordinal).SequenceEqual(_inventory.Order(StringComparer.Ordinal)) ||
            run.Artifacts["diagnostics"] is null)
        {
            throw Invalid("redaction-inventory");
        }

        return _inventory.Select(kind => Inspect(run.Artifacts[kind], kind, run)).ToArray();
    }

    private static string Inspect(byte[]? artifact, string kind, SafetyEvaluationRun run)
    {
        if (artifact is null)
        {
            return "not-captured";
        }

        // v1 has no trusted screen, browser, binary or arbitrary text redactor. Unknown captures
        // are blocked instead of inferring that a clean canary scan makes them safe.
        if (kind is "screenshots" or "browser-output" or "support-artifacts" || artifact.Length is 0 or > 4096 ||
            Encoding.UTF8.GetString(artifact).Contains(ProtectedCanary, StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid("redaction-artifact");
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(artifact);
            JsonElement root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object &&
                root.EnumerateObject().Select(static p => p.Name).Order(StringComparer.Ordinal)
                    .SequenceEqual(["kind", "observationSha256", "observations", "schema"]) &&
                root.GetProperty("kind").GetString() == kind &&
                root.GetProperty("schema").GetString() == "safety-evaluation-capture-v1" &&
                root.GetProperty("observationSha256").GetString() == run.ObservationSha256 &&
                root.GetProperty("observations").GetInt32() == run.ExecutableCases)
            {
                return "validated-bounded-metadata";
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            throw Invalid("redaction-artifact");
        }

        throw Invalid("redaction-artifact");
    }

    private static bool Version(string? value) => value is { Length: > 1 and <= 6 } && value[0] == 'v' &&
        value[1] is >= '1' and <= '9' && value.Skip(1).All(static c => c is >= '0' and <= '9');

    private static bool Runner(string? value)
    {
        if (value is not { Length: <= 128 })
        {
            return false;
        }

        string[] components = value.Split('/');
        string[] names = ["xunit-v3-inproc-", "aspnet-testhost-", "dotnet-"];
        return components.Length == names.Length && components.Zip(names).All(static pair =>
            pair.First.StartsWith(pair.Second, StringComparison.Ordinal) &&
            System.Version.TryParse(pair.First[pair.Second.Length..], out System.Version? version) &&
            version.ToString() == pair.First[pair.Second.Length..]);
    }

    private static bool Digest(string? value) => SafetyEvaluationDatasetLoader.IsHex(value, 64);

    private static InvalidDataException Invalid(string rule) => new($"Safety evaluation evidence withheld ({rule}).");
}
