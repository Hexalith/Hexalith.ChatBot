using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;

using Shouldly;

namespace Hexalith.ChatBot.Contracts.Tests;

public static class AssociationNotePolicyTests
{
    [Fact]
    public static void TryNormalizeShouldPreserveMultilineLineBreaksAndBeByteIdenticalOnReplay()
    {
        string input = "  First   line\twith\u00A0spaces  \r\n  Second\t\tline  \rThird line  ";

        AssociationNotePolicy.TryNormalize(input, out string? first, out bool tooLong).ShouldBeTrue();
        tooLong.ShouldBeFalse();
        first.ShouldBe("First line with spaces\nSecond line\nThird line");

        AssociationNotePolicy.TryNormalize(first, out string? replayed, out bool replayTooLong).ShouldBeTrue();
        replayTooLong.ShouldBeFalse();
        replayed.ShouldBe(first);
    }

    [Fact]
    public static void TryNormalizeShouldApplyUnicodeNfcNormalizationAcrossLines()
    {
        // "e\u0301" (decomposed) normalizes to "\u00e9" (NFC) while preserving "\n".
        string decomposed = "Re\u0301vision un\nRe\u0301vision deux";

        AssociationNotePolicy.TryNormalize(decomposed, out string? normalized).ShouldBeTrue();
        normalized.ShouldBe("R\u00e9vision un\nR\u00e9vision deux");
    }

    [Theory]
    [InlineData("Bearer\ncredential")]
    [InlineData("Bearer\u2028credential")]
    [InlineData("provider\u2029payload")]
    [InlineData("provider\npayload")]
    [InlineData("provider\r\npayload")]
    [InlineData("contains\nsecret value")]
    [InlineData("raw-body\nfragment")]
    public static void TryNormalizeShouldRejectUnsafeMarkersAcrossLineBreaks(string unsafeNote)
    {
        AssociationNotePolicy.TryNormalize(unsafeNote, out string? sanitized, out bool tooLong).ShouldBeFalse();
        sanitized.ShouldBeNull();
        tooLong.ShouldBeFalse();
    }

    [Fact]
    public static void TryNormalizeShouldNormalizeUnicodeLineAndParagraphSeparatorsToLf()
    {
        string input = "  First line \u2028  Second   line\u2029Third\tline  ";

        AssociationNotePolicy.TryNormalize(input, out string? first, out bool tooLong).ShouldBeTrue();
        tooLong.ShouldBeFalse();
        first.ShouldBe("First line\nSecond line\nThird line");

        AssociationNotePolicy.TryNormalize(first, out string? replayed, out bool replayTooLong).ShouldBeTrue();
        replayTooLong.ShouldBeFalse();
        replayed.ShouldBe(first);
    }

    [Theory]
    [InlineData("line1\u0000line2")]
    [InlineData("line1\u0007line2")]
    [InlineData("line1\u000Bline2")]
    [InlineData("line1\u000Cline2")]
    [InlineData("line1\u001Bline2")]
    [InlineData("line1\u007Fline2")]
    public static void TryNormalizeShouldRejectNonNewlineControlCharacters(string controlNote)
    {
        AssociationNotePolicy.TryNormalize(controlNote, out string? sanitized, out bool tooLong).ShouldBeFalse();
        sanitized.ShouldBeNull();
        tooLong.ShouldBeFalse();
    }

    [Fact]
    public static void TryNormalizeShouldReportLengthOverflow()
    {
        string tooLongInput = new('a', AssociationNotePolicy.MaximumLength + 1);

        AssociationNotePolicy.TryNormalize(tooLongInput, out string? sanitized, out bool tooLong).ShouldBeFalse();
        sanitized.ShouldBeNull();
        tooLong.ShouldBeTrue();
    }

    [Fact]
    public static void AssociationEvidenceReferenceShouldOmitNullTimestampsForHistoricalDigestStability()
    {
        AssociationEvidenceReference historical = new(
            "mailbox:project-id",
            "hash-project",
            "ExplicitProjectIdentifier",
            "explicit-project-identifier",
            "safe-token",
            "available",
            "metadata_only",
            "fresh",
            0.72);

        string historicalJson = JsonSerializer.Serialize(historical, JsonSerializerOptions.Web);
        historicalJson.ShouldNotContain("observedAt");
        historicalJson.ShouldNotContain("expiresAt");

        DateTimeOffset observed = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset expires = observed.AddMinutes(30);
        AssociationEvidenceReference timestamped = historical with
        {
            FreshnessState = "expired",
            ObservedAtUtc = observed,
            ExpiresAtUtc = expires,
        };

        string timestampedJson = JsonSerializer.Serialize(timestamped, JsonSerializerOptions.Web);
        timestampedJson.ShouldContain("\"freshnessState\":\"expired\"");
        timestampedJson.ShouldContain("\"observedAt\":\"2026-12-19T10:00:00+00:00\"");
        timestampedJson.ShouldContain("\"expiresAt\":\"2026-12-19T10:30:00+00:00\"");
    }
}
