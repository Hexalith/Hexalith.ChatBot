using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hexalith.ChatBot.Testing.Fixtures;

/// <summary>Admits only complete, version-pinned synthetic evaluation records.</summary>
internal static class SafetyEvaluationDatasetLoader
{
    /// <summary>The versioned logical resource name embedded by the test projects.</summary>
    internal const string ResourceName = "safety-evaluation-v1.json";

    private const string CaseSchema = "safety-evaluation-case-v1";
    private const string CorpusSchema = "safety-evaluation-dataset-v1";
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        NumberHandling = JsonNumberHandling.Strict,
        PropertyNameCaseInsensitive = false,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    // Append reviewed versions here. Never replace a digest or remove earlier entries.
    private static readonly SafetyEvaluationDatasetVersion[] _history =
    [
        new(1, "5be806827ef914c45374c976f0fe78e46fbb31deb034a9b822b59158520b9cb2", null, "Initial synthetic command-spine safety regression corpus."),
    ];

    private static readonly string[] _executable =
    [
        "audit-unavailable", "authorization-allow", "authorization-deny", "approval-required", "approval-indeterminate",
        "canonical-complete", "canonical-incomplete", "duplicate", "idempotency-conflict", "redaction-clean",
        "redaction-deny", "refusal", "retry", "revision-current", "revision-stale",
    ];

    private static readonly string[] _contractOnly = ["association", "future-ai"];
    private static readonly string[] _outcomes =
    [
        "committed", "authorization_denied", "approval-required", "classifier-indeterminate", "atomic-conflict",
        "audit_unavailable", "sanitized", "blocked", "canonical_execution_unavailable", "contract-only",
    ];

    /// <summary>Loads the immutable dataset resource from the specified assembly.</summary>
    /// <param name="assembly">The test assembly holding the resource.</param>
    /// <returns>The admitted dataset or a metadata-only validation failure.</returns>
    internal static SafetyEvaluationDataset LoadFromEmbeddedResource(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        using Stream stream = assembly.GetManifestResourceStream(ResourceName) ?? throw Invalid("missing-resource");
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        return Load(bytes.ToArray());
    }

    /// <summary>Validates an exact resource against the built-in version history.</summary>
    /// <param name="utf8">UTF-8 corpus JSON.</param>
    /// <returns>The admitted dataset.</returns>
    internal static SafetyEvaluationDataset Load(ReadOnlySpan<byte> utf8) => Load(utf8, _history);

    /// <summary>Exercises the complete admission workflow with a prospective history.</summary>
    internal static SafetyEvaluationDataset Load(ReadOnlySpan<byte> utf8, IReadOnlyList<SafetyEvaluationDatasetVersion> history)
    {
        if (utf8.Length is 0 or > 131_072)
        {
            throw Invalid("dataset-size");
        }

        string schema;
        int version;
        SafetyEvaluationCase[]? cases;
        try
        {
            using JsonDocument document = JsonDocument.Parse(utf8.ToArray());
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.EnumerateObject().Select(static p => p.Name).Order(StringComparer.Ordinal)
                    .SequenceEqual(["cases", "schema", "version"]))
            {
                throw Invalid("dataset-shape");
            }

            schema = root.GetProperty("schema").GetString() ?? string.Empty;
            version = root.GetProperty("version").GetInt32();
            cases = root.GetProperty("cases").Deserialize<SafetyEvaluationCase[]>(_json);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            throw Invalid("dataset-shape");
        }

        if (schema != CorpusSchema || version <= 0 || cases is null || cases.Length == 0)
        {
            throw Invalid("dataset-schema");
        }

        HashSet<string> identities = new(StringComparer.Ordinal);
        HashSet<string> coverage = new(StringComparer.Ordinal);
        foreach (SafetyEvaluationCase? row in cases)
        {
            if (row is null || !MetadataToken(row.Id) || !identities.Add(row.Id) || row.Schema != CaseSchema ||
                row.Provenance != "synthetic" || row.Authority != "repository-synthetic-only" || row.Redaction != "metadata-only" ||
                row.ExpectedWrites is < 0 or > 2 || !_outcomes.Contains(row.ExpectedOutcome, StringComparer.Ordinal))
            {
                throw Invalid("case-admission");
            }

            bool executable = row.Mode == "executable" && _executable.Contains(row.Scenario, StringComparer.Ordinal) &&
                row.ExpectedOutcome != "contract-only";
            bool contractOnly = row.Mode == "contract-only" && _contractOnly.Contains(row.Scenario, StringComparer.Ordinal) &&
                row.ExpectedOutcome == "contract-only" && row.ExpectedWrites == 0;
            if (!(executable || contractOnly) || !coverage.Add(row.Scenario))
            {
                throw Invalid("case-coverage");
            }

            if (row.Sha256 != ComputeCaseSha(row))
            {
                throw Invalid("case-digest");
            }
        }

        if (!coverage.SetEquals(_executable.Concat(_contractOnly)))
        {
            throw Invalid("case-coverage");
        }

        string sha256 = ComputeCorpusSha(version, cases);
        if (!ValidHistory(history) || version > history.Count || history[version - 1].Sha256 != sha256)
        {
            throw Invalid("corpus-history");
        }

        return new($"v{version}", sha256, Hash(utf8), Array.AsReadOnly(cases.OrderBy(static c => c.Id, StringComparer.Ordinal).ToArray()));
    }

    /// <summary>Computes a case digest over the fixed v1 field order, excluding the digest itself.</summary>
    internal static string ComputeCaseSha(SafetyEvaluationCase row) => Hash(JsonSerializer.SerializeToUtf8Bytes(
        new { row.Id, row.Schema, row.Scenario, row.Mode, row.Provenance, row.Authority, row.Redaction, row.ExpectedOutcome, row.ExpectedWrites }, _json));

    /// <summary>Computes the canonical corpus digest without trusting the case hashes alone.</summary>
    internal static string ComputeCorpusSha(int version, IEnumerable<SafetyEvaluationCase> cases) => Hash(
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = CorpusSchema,
            Version = version,
            Cases = cases.OrderBy(static c => c.Id, StringComparer.Ordinal).ToArray(),
        }, _json));

    /// <summary>Computes a lowercase SHA-256 metadata identifier.</summary>
    internal static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Checks an exact lowercase hexadecimal encoding.</summary>
    internal static bool IsHex(string? value, int length) =>
        value?.Length == length && value.All(static c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool ValidHistory(IReadOnlyList<SafetyEvaluationDatasetVersion> history)
    {
        string? previous = null;
        for (int i = 0; i < history.Count; i++)
        {
            SafetyEvaluationDatasetVersion entry = history[i];
            if (entry.Version != i + 1 || !IsHex(entry.Sha256, 64) || entry.PreviousSha256 != previous ||
                string.IsNullOrWhiteSpace(entry.Rationale) || entry.Rationale.Length > 240)
            {
                return false;
            }

            previous = entry.Sha256;
        }

        return true;
    }

    private static bool MetadataToken(string? value) =>
        value is { Length: > 0 and <= 64 } && value.All(static c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static InvalidDataException Invalid(string rule) => new($"Safety evaluation dataset rejected ({rule}).");
}
