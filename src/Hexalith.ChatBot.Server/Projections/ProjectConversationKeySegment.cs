using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>
/// Produces collision-free, segment-encoded physical partition keys for project-conversation read models.
/// Ordinary safe identifiers remain human-readable, while separator characters (<c>:</c>, <c>%</c>, <c>/</c>) and
/// reserved structural namespace names are percent-encoded bijectively so adversarial identifiers cannot collide
/// across tenants, projects, items, or index keys.
/// </summary>
internal static class ProjectConversationKeySegment
{
    private static readonly HashSet<string> ReservedProjectSegments = new(StringComparer.Ordinal)
    {
        "projects",
        "proposal",
        "association",
        "tenants",
    };

    private static readonly HashSet<string> ReservedItemSegments = new(StringComparer.Ordinal)
    {
        "index",
        "items",
        "participants",
        "attachments",
        "approval",
        "approval-event",
        "failure-state",
        "ai-outcome",
        "task-intent",
    };

    /// <summary>Validates a project identifier for conversation queries and storage boundaries.</summary>
    /// <param name="value">The candidate project identifier.</param>
    /// <returns><see langword="true"/> when the identifier is a bounded safe token without UPN/path/delimiter smuggling.</returns>
    public static bool IsSafeProjectId(string? value)
        => !string.IsNullOrWhiteSpace(value)
            && value.Length <= 256
            && AuditMetadata.IsSafeStableIdentifier(value)
            && !value.Contains('@', StringComparison.Ordinal)
            && !value.Contains('|', StringComparison.Ordinal)
            && !value.Contains("..", StringComparison.Ordinal)
            && char.IsAsciiLetterOrDigit(value[0]);

    /// <summary>Percent-encodes one physical key segment so delimiters and escape characters cannot collide.</summary>
    /// <param name="segment">The raw key segment value.</param>
    /// <returns>The encoded key segment.</returns>
    public static string Encode(string segment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);
        return Uri.EscapeDataString(segment);
    }

    /// <summary>Encodes a project identifier segment without colliding with tenant-level structural index segments.</summary>
    /// <param name="projectId">The project identifier.</param>
    /// <returns>The collision-free encoded project segment.</returns>
    public static string EncodeProjectId(string projectId)
    {
        string encoded = Encode(projectId);
        return ReservedProjectSegments.Contains(encoded)
            ? EscapeLeadingAscii(encoded)
            : encoded;
    }

    /// <summary>Encodes an intake identifier segment without colliding with tenant-level structural index segments.</summary>
    /// <param name="intakeId">The intake identifier.</param>
    /// <returns>The collision-free encoded intake segment.</returns>
    public static string EncodeIntakeId(string intakeId)
    {
        string encoded = Encode(intakeId);
        return ReservedProjectSegments.Contains(encoded)
            ? EscapeLeadingAscii(encoded)
            : encoded;
    }

    /// <summary>Encodes an item identifier segment without colliding with project-level structural suffix segments.</summary>
    /// <param name="itemId">The conversation item identifier.</param>
    /// <returns>The collision-free encoded item segment.</returns>
    public static string EncodeItemId(string itemId)
    {
        string encoded = Encode(itemId);
        return ReservedItemSegments.Contains(encoded)
            ? EscapeLeadingAscii(encoded)
            : encoded;
    }

    /// <summary>Builds the exact physical key prefix for all conversation items belonging to one tenant and project.</summary>
    /// <param name="tenantId">The trusted tenant identifier.</param>
    /// <param name="projectId">The project identifier.</param>
    /// <returns>The collision-free physical key prefix.</returns>
    public static string ProjectItemPrefix(string tenantId, string projectId)
        => $"{Encode(tenantId)}:project-conversation:{EncodeProjectId(projectId)}:";

    /// <summary>Builds the tenant- and project-scoped physical key for a captured task intent record.</summary>
    /// <param name="tenantId">The trusted tenant identifier.</param>
    /// <param name="projectId">The project identifier.</param>
    /// <param name="taskIntentId">The task-intent identifier.</param>
    /// <returns>The collision-free physical task-intent key.</returns>
    public static string TaskIntentKey(string tenantId, string projectId, string taskIntentId)
        => $"{Encode(tenantId)}:project-conversation:{EncodeProjectId(projectId)}:task-intent:{Encode(taskIntentId)}";

    private static string EscapeLeadingAscii(string encoded)
        => $"%{(int)encoded[0]:X2}{encoded[1..]}";
}
