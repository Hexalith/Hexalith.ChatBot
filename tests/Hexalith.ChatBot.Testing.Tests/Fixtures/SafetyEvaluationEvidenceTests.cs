using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Testing.Fixtures;

using Shouldly;

namespace Hexalith.ChatBot.Testing.Tests.Fixtures;

/// <summary>Tests the evidence redaction gate and reproducibility authority limits.</summary>
public sealed class SafetyEvaluationEvidenceTests
{
    private static readonly DateTimeOffset _time = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly string _digest = SafetyEvaluationDatasetLoader.Hash("synthetic-control"u8);

    /// <summary>Publication returns only exact run metadata, review status, counts and authority limits.</summary>
    [Fact]
    public void ReproducibleDirtyRunRemainsBoundToItsBaseAndSource()
    {
        string manifest = Publish(Run(), Run(2));
        using JsonDocument document = JsonDocument.Parse(manifest);
        JsonElement root = document.RootElement;
        root.GetProperty("acceptanceAuthority").GetString().ShouldBe("none");
        root.GetProperty("openGates").EnumerateArray().Select(static gate => gate.GetString()).ShouldBe(["A5", "A6", "A13", "A9a-exact"]);
        root.GetProperty("provenance").GetProperty("codeRevision").GetString().ShouldBe(_digest[..40]);
        root.GetProperty("provenance").GetProperty("sourceSha256").GetString().ShouldBe(_digest);
        root.GetProperty("provenance").GetProperty("dirty").GetBoolean().ShouldBeTrue();
        root.GetProperty("inventory").GetArrayLength().ShouldBe(6);
        root.GetProperty("independentVerification").GetProperty("status").GetString().ShouldBe("reproduced-in-fresh-sandbox");
        root.GetProperty("independentVerification").GetProperty("referenceSha256").GetString().ShouldNotBeNullOrWhiteSpace();
        manifest.ShouldNotContain("safety-evaluation-capture-v1");
        manifest.ShouldNotContain(SafetyEvaluationEvidence.ProtectedCanary);
    }

    /// <summary>Unreadable, unlisted, missing, opaque, or canary-bearing captures withhold the manifest.</summary>
    [Theory]
    [InlineData("missing", "redaction-inventory")]
    [InlineData("unlisted", "redaction-inventory")]
    [InlineData("diagnostics-disabled", "redaction-inventory")]
    [InlineData("logs", "redaction-artifact")]
    [InlineData("traces", "redaction-artifact")]
    [InlineData("screenshots", "redaction-artifact")]
    [InlineData("browser-output", "redaction-artifact")]
    [InlineData("support-artifacts", "redaction-artifact")]
    [InlineData("diagnostics", "redaction-artifact")]
    public void MissingOrUnreviewableArtifactWithholdsEvidence(string variant, string reason)
    {
        SafetyEvaluationRun run = Run();
        var inventory = new Dictionary<string, byte[]?>(run.Artifacts);
        switch (variant)
        {
            case "missing": inventory.Remove("logs"); break;
            case "unlisted": inventory["unexpected"] = null; break;
            case "diagnostics-disabled": inventory["diagnostics"] = null; break;
            case "screenshots":
            case "browser-output":
            case "support-artifacts":
                inventory[variant] = [0xff, 0x0d, 0xfe];
                break;
            case "traces": inventory[variant] = "{\"mode\":\"apparently-clean\"}"u8.ToArray(); break;
            default: inventory[variant] = Encoding.UTF8.GetBytes(SafetyEvaluationEvidence.ProtectedCanary); break;
        }

        Should.Throw<InvalidDataException>(() => Publish(run with { Artifacts = inventory }, Run(2)))
            .Message.ShouldBe($"Safety evaluation evidence withheld ({reason}).");
    }

    /// <summary>Stale, unknown or mismatched reruns do not become verified evidence.</summary>
    [Fact]
    public void RejectsStaleIncompleteAndMismatchedProvenance()
    {
        SafetyEvaluationRun original = Run();
        SafetyEvaluationRun verifier = Run(2);
        Should.Throw<InvalidDataException>(() => Publish(original, original));
        Should.Throw<InvalidDataException>(() => Publish(original, verifier with
        {
            Provenance = verifier.Provenance with { SourceSha256 = SafetyEvaluationDatasetLoader.Hash("edited"u8) },
        }));
        Should.Throw<InvalidDataException>(() => Publish(original, verifier with
        {
            Provenance = verifier.Provenance with { BuildSha256 = SafetyEvaluationDatasetLoader.Hash("other-binary"u8) },
        }));
        Should.Throw<InvalidDataException>(() => Publish(original, verifier with
        {
            Provenance = verifier.Provenance with { CodeRevision = verifier.Provenance.CodeRevision[..8] },
        }));
        Should.Throw<InvalidDataException>(() => SafetyEvaluationEvidence.Publish(original, verifier, _time.AddHours(2), TimeSpan.FromHours(1)));
        string differentOutcome = SafetyEvaluationDatasetLoader.Hash("different-observation"u8);
        Should.Throw<InvalidDataException>(() => Publish(original, verifier with
        {
            ObservationSha256 = differentOutcome,
            Artifacts = SafetyEvaluationEvidence.Inventory(differentOutcome, verifier.ExecutableCases),
        })).Message.ShouldBe("Safety evaluation evidence withheld (verification-mismatch).");
    }

    private static SafetyEvaluationRun Run(int offset = 0) => new(
        new("v1", _digest, _digest, "safety-evaluation-sandbox-v1", _digest, "chatbot-http-v1", _digest, _digest[..40],
            true, _digest, SafetyEvaluationEvidence.Configuration, 111, "xunit-v3-inproc-4.0.3/aspnet-testhost-11.0.0.0/dotnet-11.0.0",
            _time.AddSeconds(offset), _time.AddSeconds(offset + 1), _digest),
        "passed", _digest, 15, 2, SafetyEvaluationEvidence.Inventory(_digest, 15));

    private static string Publish(SafetyEvaluationRun run, SafetyEvaluationRun verifier) =>
        SafetyEvaluationEvidence.Publish(run, verifier, _time.AddMinutes(1), TimeSpan.FromHours(1));
}
