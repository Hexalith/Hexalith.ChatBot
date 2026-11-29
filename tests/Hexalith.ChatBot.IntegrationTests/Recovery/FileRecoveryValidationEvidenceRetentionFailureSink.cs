using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

/// <summary>Writes bounded retention-failure markers to a root independent of the canonical evidence directory.</summary>
internal sealed class FileRecoveryValidationEvidenceRetentionFailureSink :
    IRecoveryValidationEvidenceRetentionFailureSink
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions SerializerOptions =
        new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _markerRoot;

    /// <summary>Initializes a contained marker writer and rejects overlapping evidence and marker roots.</summary>
    public FileRecoveryValidationEvidenceRetentionFailureSink(
        string markerDirectory,
        string evidenceDirectory)
        => _markerRoot = ValidateMarkerRoot(markerDirectory, evidenceDirectory);

    /// <summary>Prepares the independent marker root and removes only the previous attempt's reserved files.</summary>
    internal static string PrepareForAttempt(string markerDirectory, string evidenceDirectory)
    {
        string markerRoot = ResolveDirectoryPath(new DirectoryInfo(ValidateMarkerRoot(markerDirectory, evidenceDirectory)));
        string evidenceRoot = ResolveDirectoryPath(new DirectoryInfo(evidenceDirectory));
        RequireIndependentMarkerRoot(markerRoot, evidenceRoot);
        Directory.CreateDirectory(markerRoot);

        foreach (string jobId in LiveRecoveryValidationJobs.All)
        {
            foreach (string scenario in RecoveryValidationEvidenceRetentionFailureMarker.ScenariosFor(jobId))
            {
                File.Delete(Path.Combine(markerRoot, MarkerFileName(jobId, scenario)));
            }
        }

        File.Delete(Path.Combine(markerRoot, LiveRecoveryValidationAttemptSummary.FileName));
        return markerRoot;
    }

    /// <inheritdoc />
    public async ValueTask RecordAsync(
        RecoveryValidationEvidenceRetentionFailureMarker marker,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(marker);
        if (!marker.IsValid())
        {
            throw new InvalidOperationException("The retention-failure marker failed bounded metadata validation.");
        }

        string markerPath = Path.GetFullPath(
            Path.Combine(_markerRoot, MarkerFileName(marker.JobId, marker.Scenario)));
        if (!IsSameOrContained(markerPath, _markerRoot, PathComparison)
            || string.Equals(markerPath, _markerRoot, PathComparison))
        {
            throw new InvalidOperationException("The retention-failure marker path escaped its configured root.");
        }

        string json = JsonSerializer.Serialize(marker, SerializerOptions);
        if (Utf8NoBom.GetByteCount(json) > RecoveryValidationEvidenceRetentionFailureMarker.MaximumSerializedBytes)
        {
            throw new InvalidOperationException("The retention-failure marker exceeded its serialized size bound.");
        }

        Directory.CreateDirectory(_markerRoot);
        string temporaryPath = $"{markerPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            // The temporary file is a sibling, so the final rename stays on one filesystem. A cancellation or process
            // interruption during the write cannot truncate a marker from an earlier attempt; only a complete file is
            // atomically moved over the deterministic destination.
            await File.WriteAllTextAsync(temporaryPath, json, Utf8NoBom, cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, markerPath, overwrite: true);
        }
        finally
        {
            // Cleanup must never replace the real failure. An undeletable or raced sibling would otherwise surface as
            // the reported exception, hiding why the marker write failed in the first place.
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static StringComparison PathComparison
        => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    private static string ValidateMarkerRoot(string markerDirectory, string evidenceDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markerDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(evidenceDirectory);
        if (!Path.IsPathFullyQualified(markerDirectory) || !Path.IsPathFullyQualified(evidenceDirectory))
        {
            throw new ArgumentException("Recovery evidence and retention-failure roots must be absolute paths.");
        }

        string markerRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(markerDirectory));
        string evidenceRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(evidenceDirectory));
        RequireIndependentMarkerRoot(markerRoot, evidenceRoot);
        return markerRoot;
    }

    private static void RequireIndependentMarkerRoot(string markerRoot, string evidenceRoot)
    {
        // Case sensitivity can vary by mount, so roots that may alias cannot establish that cleanup is independent.
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        if (string.Equals(markerRoot, Path.GetPathRoot(markerRoot), comparison)
            || IsSameOrContained(markerRoot, evidenceRoot, comparison)
            || IsSameOrContained(evidenceRoot, markerRoot, comparison))
        {
            throw new ArgumentException(
                "The retention-failure root must be a dedicated directory independent of the canonical evidence directory.");
        }
    }

    private static string ResolveDirectoryPath(DirectoryInfo directory, int remainingLinks = 40)
    {
        if (directory.Parent is not { } parent)
        {
            return directory.FullName;
        }

        // Resolve the parent first so a linked ancestor is detected even when the leaf does not exist yet.
        DirectoryInfo candidate = new(Path.Combine(ResolveDirectoryPath(parent, remainingLinks), directory.Name));
        if (candidate.LinkTarget is null && (!candidate.Exists || (candidate.Attributes & FileAttributes.ReparsePoint) == 0))
        {
            return candidate.FullName;
        }

        if (remainingLinks == 0 || candidate.ResolveLinkTarget(returnFinalTarget: false) is not { } target)
        {
            throw new ArgumentException("A recovery evidence or retention-failure directory link could not be resolved.");
        }

        return ResolveDirectoryPath(new DirectoryInfo(target.FullName), remainingLinks - 1);
    }

    private static bool IsSameOrContained(string candidatePath, string rootPath, StringComparison comparison)
    {
        string candidate = Path.GetFullPath(candidatePath);
        string root = Path.GetFullPath(rootPath);
        if (string.Equals(candidate, root, comparison))
        {
            return true;
        }

        string rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return candidate.StartsWith(rootPrefix, comparison);
    }

    private static string MarkerFileName(string jobId, string scenario)
        => $"{Sanitize(jobId)}-{Sanitize(scenario)}.retention-failure.json";

    private static string Sanitize(string token)
    {
        if (!AuditMetadata.IsSafeStableIdentifier(token))
        {
            throw new InvalidOperationException("The retention-failure marker contained an unsafe filename token.");
        }

        return new string(token.Select(static character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_'
                ? character
                : '-').ToArray());
    }
}
