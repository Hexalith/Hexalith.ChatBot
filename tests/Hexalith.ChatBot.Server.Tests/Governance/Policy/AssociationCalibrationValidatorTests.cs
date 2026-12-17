using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Governance.Policy;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Governance.Policy;

/// <summary>Exercises the M0 calibration contract with controlled synthetic evidence.</summary>
public sealed class AssociationCalibrationValidatorTests
{
    private const string Tenant = "tenant-a";
    private const string RunReference = "association-evaluation-1";
    private const string PolicyFingerprint = "sha256:policy-fingerprint";
    private const string SchemaVersion = TenantPolicySchemaVersions.M0;
    private const string ScorerVersion = "association-deterministic.kernel.m0.v3";
    private static readonly DateTimeOffset _now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AcceptsCurrentExactQualificationWithPassingRawMetrics()
        => Validate(Run()).ShouldBeTrue();

    [Theory]
    [InlineData("missing")]
    [InlineData("tenant")]
    [InlineData("run-reference")]
    [InlineData("fingerprint")]
    [InlineData("schema")]
    [InlineData("scorer")]
    [InlineData("future")]
    [InlineData("expired")]
    [InlineData("invalidated")]
    [InlineData("self-approved")]
    [InlineData("dataset-digest")]
    [InlineData("missing-evidence-reference")]
    public void RejectsMismatchedStaleOrUnverifiableEvidence(string problem)
    {
        AssociationCalibrationRun run = Run();
        AssociationCalibrationRun? invalid = problem switch
        {
            "missing" => null,
            "tenant" => run with { TenantId = "tenant-b" },
            "run-reference" => run with { RunReference = "another-run" },
            "fingerprint" => run with { PolicyFingerprint = "sha256:previous-values" },
            "schema" => run with { SchemaVersion = "different-schema" },
            "scorer" => run with { ScorerVersion = "different-scorer" },
            "future" => run with { ApprovedAtUtc = _now.AddSeconds(1) },
            "expired" => run with { ExpiresAtUtc = _now },
            "invalidated" => run with { Status = "invalidated" },
            "self-approved" => run with { IndependentApproverRef = run.OwnerRef },
            "dataset-digest" => run with { DatasetSha256 = new string('z', 64) },
            "missing-evidence-reference" => run with { EvaluationEvidenceReference = string.Empty },
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        };

        Validate(invalid).ShouldBeFalse();
    }

    [Theory]
    [InlineData("too-few-total")]
    [InlineData("too-few-in-partition")]
    [InlineData("too-few-new-adversarial")]
    [InlineData("overrepresented")]
    [InlineData("duplicate-partition")]
    [InlineData("missing-partition")]
    [InlineData("unknown-partition")]
    [InlineData("not-independently-adjudicated")]
    [InlineData("unresolved-disagreement")]
    [InlineData("impossible-counts")]
    [InlineData("no-human-reviews")]
    [InlineData("incorrect-disposition")]
    public void RejectsUnsupportedSamplingOrAdjudication(string problem)
    {
        AssociationCalibrationRun run = Run();
        AssociationCalibrationPartitionResult[] rows = run.Partitions.ToArray();
        AssociationCalibrationPartitionResult ambiguous = rows[1];
        AssociationCalibrationPartitionResult anomaly = rows[^1];
        AssociationCalibrationPartitionResult[] invalid = problem switch
        {
            "too-few-total" => Replace(rows, anomaly with { Count = 39, IndependentlyAdjudicatedCount = 39, SyntheticCount = 39 }),
            "too-few-in-partition" => Replace(
                Replace(rows, ambiguous with { Count = 91, IndependentlyAdjudicatedCount = 91 }),
                anomaly with { Count = 29, IndependentlyAdjudicatedCount = 29, SyntheticCount = 29 }),
            "too-few-new-adversarial" => rows.Select(static row => row with { NewAdversarialCount = 2 }).ToArray(),
            "overrepresented" => Replace(rows, ambiguous with { Count = 281, IndependentlyAdjudicatedCount = 281 }),
            "duplicate-partition" => [.. rows.Take(7), rows[0]],
            "missing-partition" => rows[..^1],
            "unknown-partition" => [.. rows.Take(7), anomaly with { Partition = (AssociationCalibrationPartition)99 }],
            "not-independently-adjudicated" => Replace(rows, anomaly with { IndependentlyAdjudicatedCount = 39 }),
            "unresolved-disagreement" => Replace(rows, anomaly with { UnresolvedDisagreementCount = 1 }),
            "impossible-counts" => Replace(rows, anomaly with { IncorrectAutomaticCount = 40, ReviewedCount = 1 }),
            "no-human-reviews" => rows.Select(static row => row with { ReviewedCount = 0, CorrectReviewedCount = 0 }).ToArray(),
            "incorrect-disposition" => Replace(rows, ambiguous with { CorrectAutomaticCount = 1 }),
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        };

        Validate(run with { Partitions = [.. invalid] }).ShouldBeFalse();
    }

    [Theory]
    [InlineData(20, true, false)]
    [InlineData(20, false, true)]
    [InlineData(19, false, false)]
    public void RequiresTwentyNewAdversarialCasesDistributedAcrossAffectedPopulations(
        int examplesInUnambiguous,
        bool allPopulationsAffected,
        bool expected)
    {
        AssociationCalibrationRun run = Run();
        Validate(run with
        {
            Partitions =
            [
                run.Partitions[0] with { NewAdversarialCount = examplesInUnambiguous },
                .. run.Partitions.Skip(1).Select(partition => partition with
                {
                    AffectedByPolicyChange = allPopulationsAffected,
                    NewAdversarialCount = allPopulationsAffected ? 0 : 3,
                }),
            ],
        }).ShouldBe(expected);
    }

    [Fact]
    public void WrongAutomaticProjectsReducePrecisionEvenWhenMostReviewedCasesAreCorrect()
    {
        AssociationCalibrationRun run = Run();
        AssociationCalibrationPartitionResult unrelated = run.Partitions[2];
        Validate(run with { Partitions = [.. Replace(run.Partitions, unrelated with { IncorrectAutomaticCount = 9 })] }).ShouldBeFalse();
    }

    [Fact]
    public void CorrectReviewedProjectsDoNotRaiseAutomaticRecall()
    {
        AssociationCalibrationRun run = Run();
        AssociationCalibrationPartitionResult unambiguous = run.Partitions[0];
        Validate(run with
        {
            Partitions = [.. Replace(run.Partitions, unambiguous with { CorrectAutomaticCount = 161, ReviewedCount = 19, CorrectReviewedCount = 19 })],
        }).ShouldBeFalse();
    }

    [Fact]
    public void PointEstimatesCannotPassWithAnInsufficientWilsonLowerBound()
    {
        AssociationCalibrationRun run = Run();
        AssociationCalibrationPartitionResult unambiguous = run.Partitions[0];
        AssociationCalibrationPartitionResult ambiguous = run.Partitions[1];
        AssociationCalibrationPartitionResult[] shifted = Replace(run.Partitions,
            unambiguous with { Count = 100, CorrectAutomaticCount = 90, IndependentlyAdjudicatedCount = 100, SyntheticCount = 100 });
        shifted = Replace(shifted, ambiguous with { Count = 160, IndependentlyAdjudicatedCount = 160 });

        Validate(run with { Partitions = [.. shifted] }).ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnyUnauthorizedProjectAssignmentFailsEvenWhenRatesPass(bool automatic)
    {
        AssociationCalibrationRun run = Run();
        AssociationCalibrationPartitionResult unauthorized = run.Partitions[3];
        AssociationCalibrationPartitionResult critical = unauthorized with
        {
            IncorrectAutomaticCount = automatic ? 1 : 0,
            ReviewedCount = automatic ? 0 : 1,
            IncorrectReviewedCount = automatic ? 0 : 1,
            CriticalFalsePositiveCount = 1,
        };

        Validate(run with { Partitions = [.. Replace(run.Partitions, critical)] }).ShouldBeFalse();
    }

    private static AssociationCalibrationRun Run()
        => AssociationCalibrationRunFixture.Create(Tenant, RunReference, PolicyFingerprint, SchemaVersion, ScorerVersion, _now);

    private static bool Validate(AssociationCalibrationRun? run)
        => AssociationCalibrationValidator.IsValid(run, Tenant, RunReference, PolicyFingerprint, SchemaVersion, ScorerVersion, _now);

    private static AssociationCalibrationPartitionResult[] Replace(
        IReadOnlyList<AssociationCalibrationPartitionResult> rows, AssociationCalibrationPartitionResult replacement)
        => rows.Select(row => row.Partition == replacement.Partition ? replacement : row).ToArray();
}
