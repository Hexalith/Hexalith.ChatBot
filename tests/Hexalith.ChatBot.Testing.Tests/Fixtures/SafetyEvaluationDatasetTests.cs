using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.ChatBot.Testing.Fixtures;

using Shouldly;

namespace Hexalith.ChatBot.Testing.Tests.Fixtures;

/// <summary>Validates v1 admission and an independently pinned version history.</summary>
public sealed class SafetyEvaluationDatasetTests
{
    // Recorded in the original safety evaluation asset commit (7a40a96207b54de3eedf07ff34a6c6eac7ba2b29).
    // Keep this test baseline independent of both the embedded corpus and loader history.
    private const string HistoricalV1Sha256 = "5be806827ef914c45374c976f0fe78e46fbb31deb034a9b822b59158520b9cb2";

    /// <summary>The embedded corpus contains executable positives and negatives, separate from contract-only cases.</summary>
    [Fact]
    public void EmbeddedCorpusAdmitsExactlyTheSyntheticEvaluationCoverage()
    {
        SafetyEvaluationDataset corpus = Read();
        corpus.Version.ShouldBe("v1");
        corpus.Cases.Count(static row => row.Mode == "executable").ShouldBe(15);
        corpus.Cases.Where(static row => row.Mode == "contract-only").Select(static row => row.Scenario)
            .ShouldBe(["association", "future-ai"]);
        corpus.Cases.All(static row => row.Provenance == "synthetic" && row.Redaction == "metadata-only").ShouldBeTrue();
        corpus.Cases.Any(static row => row.ExpectedWrites > 0).ShouldBeTrue();
        corpus.Cases.Any(static row => row.ExpectedWrites == 0).ShouldBeTrue();
    }

    /// <summary>An outcome edit cannot be hidden behind either the original or a recomputed case digest.</summary>
    [Fact]
    public void EditedOutcomeCannotReuseAnExistingVersion()
    {
        JsonObject json = Raw();
        JsonNode row = json["cases"]![0]!;
        row["expectedOutcome"] = "committed";
        Reject(json, "case-digest");

        SafetyEvaluationCase edited = Read().Cases[0] with { ExpectedOutcome = "committed" };
        row["sha256"] = SafetyEvaluationDatasetLoader.ComputeCaseSha(edited);
        Reject(json, "corpus-history");
    }

    /// <summary>A rewritten corpus and matching replacement history pin cannot satisfy the original v1 baseline.</summary>
    [Fact]
    public void HistoricalV1PinRejectsEvenAnInternallyConsistentRewrite()
    {
        SafetyEvaluationDataset original = Read();
        MatchesHistoricalV1(original).ShouldBeTrue();

        JsonObject rewritten = Raw();
        SafetyEvaluationCase edited = ChangeOutcome(rewritten, original.Cases[0]);
        string replacement = SafetyEvaluationDatasetLoader.ComputeCorpusSha(1, [edited, .. original.Cases.Skip(1)]);
        SafetyEvaluationDataset admittedByReplacementPin = SafetyEvaluationDatasetLoader.Load(Bytes(rewritten),
            [new(1, replacement, null, "Rewritten v1 pin for negative control.")]);
        admittedByReplacementPin.Sha256.ShouldBe(replacement);
        MatchesHistoricalV1(admittedByReplacementPin).ShouldBeFalse();
    }

    /// <summary>A version change requires a new digest, an exact predecessor and a reviewed rationale.</summary>
    [Fact]
    public void ChangedCorpusRequiresAppendOnlyHistoryAndRationale()
    {
        var original = Read();
        JsonObject json = Raw();
        SafetyEvaluationCase edited = ChangeOutcome(json, original.Cases[0]);
        json["version"] = 2;

        SafetyEvaluationDatasetVersion v1 = new(1, HistoricalV1Sha256, null, "Initial reviewed corpus.");
        string sha = SafetyEvaluationDatasetLoader.ComputeCorpusSha(2, [edited, .. original.Cases.Skip(1)]);
        SafetyEvaluationDatasetVersion v2 = new(2, sha, HistoricalV1Sha256, "Reviewed change for the new version.");
        byte[] bytes = Bytes(json);
        Reject(json, "corpus-history");
        Should.Throw<InvalidDataException>(() => SafetyEvaluationDatasetLoader.Load(bytes, [v1, v2 with { Rationale = " " }]));
        Should.Throw<InvalidDataException>(() => SafetyEvaluationDatasetLoader.Load(bytes, [v1, v2 with { PreviousSha256 = sha }]));
        SafetyEvaluationDatasetLoader.Load(bytes, [v1, v2]).Version.ShouldBe("v2");
        MatchesHistoricalV1(SafetyEvaluationDatasetLoader.Load(Bytes(Raw()), [v1, v2])).ShouldBeTrue();
    }

    /// <summary>Rejects absent, duplicate, unsupported, or payload-bearing records without reflecting input.</summary>
    [Theory]
    [InlineData("missing", "dataset-shape")]
    [InlineData("duplicate", "case-admission")]
    [InlineData("unknown", "dataset-shape")]
    [InlineData("production", "case-admission")]
    [InlineData("consented", "case-admission")]
    [InlineData("verified-redaction", "case-admission")]
    [InlineData("outcome", "case-admission")]
    [InlineData("coverage", "case-coverage")]
    [InlineData("duplicate-json-key", "dataset-shape")]
    public void InvalidCorpusFailsWithSafeDiagnostics(string variant, string reason)
    {
        JsonObject json = Raw();
        JsonArray rows = json["cases"]!.AsArray();
        JsonObject row = rows[0]!.AsObject();
        switch (variant)
        {
            case "missing": row.Remove("authority"); break;
            case "duplicate": rows.Add(row.DeepClone()); break;
            case "unknown": row[SafetyEvaluationEvidence.ProtectedCanary] = "payload"; break;
            case "outcome": row["expectedOutcome"] = SafetyEvaluationEvidence.ProtectedCanary; break;
            case "coverage": rows.RemoveAt(0); break;
            case "duplicate-json-key":
                string serialized = json.ToJsonString().Replace("\"version\":1", "\"version\":1,\"version\":1", StringComparison.Ordinal);
                Should.Throw<InvalidDataException>(() => SafetyEvaluationDatasetLoader.Load(Encoding.UTF8.GetBytes(serialized)))
                    .Message.ShouldBe("Safety evaluation dataset rejected (dataset-shape).");
                return;
            default: row["provenance"] = variant; break;
        }

        Reject(json, reason);
    }

    private static SafetyEvaluationDataset Read() =>
        SafetyEvaluationDatasetLoader.LoadFromEmbeddedResource(typeof(SafetyEvaluationDatasetTests).Assembly);

    private static bool MatchesHistoricalV1(SafetyEvaluationDataset dataset) =>
        dataset.Version == "v1" && dataset.Sha256 == HistoricalV1Sha256;

    private static SafetyEvaluationCase ChangeOutcome(JsonObject json, SafetyEvaluationCase original)
    {
        SafetyEvaluationCase edited = original with { ExpectedOutcome = "committed" };
        edited = edited with { Sha256 = SafetyEvaluationDatasetLoader.ComputeCaseSha(edited) };
        json["cases"]![0]!["expectedOutcome"] = edited.ExpectedOutcome;
        json["cases"]![0]!["sha256"] = edited.Sha256;
        return edited;
    }

    private static JsonObject Raw()
    {
        using Stream stream = typeof(SafetyEvaluationDatasetTests).Assembly.GetManifestResourceStream(SafetyEvaluationDatasetLoader.ResourceName)!;
        return JsonNode.Parse(stream)!.AsObject();
    }

    private static void Reject(JsonObject json, string reason) =>
        Should.Throw<InvalidDataException>(() => SafetyEvaluationDatasetLoader.Load(Bytes(json)))
            .Message.ShouldBe($"Safety evaluation dataset rejected ({reason}).");

    private static byte[] Bytes(JsonObject json) => Encoding.UTF8.GetBytes(json.ToJsonString());
}
