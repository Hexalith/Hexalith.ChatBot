using System.Security.Cryptography;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.EventStore.Contracts.Projections;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>One pure normalization for persisted capture, delivery, replay and freshness verification.</summary>
internal static class MailboxAssociationContextFold
{
    /// <summary>The single canonical event discriminator this fold consumes.</summary>
    public static readonly string CaptureType = typeof(MailboxMessageIntakeCaptured).FullName!;

    /// <summary>Reads the same first accepted capture as the write-once aggregate, never the stream head.</summary>
    public static MailboxAssociationContextView? FirstCapture(ProjectionRequest request)
    {
        ProjectionEventDto? first = request.Events.FirstOrDefault(static item => IsCapture(item.EventTypeName));
        return first is null ? null : Normalize(request.TenantId, request.AggregateId, first);
    }

    /// <summary>Checks an exact fully qualified CLR discriminator with optional EventStore assembly suffix.</summary>
    public static bool IsCapture(string eventType) => ExactType(eventType, CaptureType);

    /// <summary>Matches a canonical stored CLR discriminator without accepting a short-name alias.</summary>
    public static bool ExactType(string? actual, string expected)
        => actual is not null && (actual == expected || actual.StartsWith(expected + ",", StringComparison.Ordinal));

    /// <summary>Normalizes a capture only when it binds exactly to the source stream.</summary>
    public static MailboxAssociationContextView Normalize(string tenantId, string intakeId, ProjectionEventDto item)
        => Normalize(tenantId, intakeId, item, out _);

    /// <summary>Returns the verified capture event alongside its normalized view for internal source validation.</summary>
    public static MailboxAssociationContextView Normalize(
        string tenantId, string intakeId, ProjectionEventDto item, out MailboxMessageIntakeCaptured capture)
    {
        if (!MailboxAssociationProjectionBinding.IsIntakeId(intakeId) || !IsCapture(item.EventTypeName) ||
            item is not { SequenceNumber: > 0, SerializationFormat: "json", Payload.Length: > 0 and <= 1_048_576 } ||
            item.Timestamp == default || !AuditMetadata.IsSafeStableIdentifier(item.MessageId))
        {
            throw new InvalidDataException("invalid-capture-evidence");
        }

        MailboxMessageIntakeCaptured? captured = JsonSerializer.Deserialize<MailboxMessageIntakeCaptured>(item.Payload, JsonSerializerOptions.Web);
        if (captured is null || captured.IntakeId != intakeId || captured.SchemaVersion <= 0 ||
            !BoundedReference(captured.MailboxId) || !BoundedReference(captured.ConversationId) ||
            (captured.ThreadId is not null && !BoundedReference(captured.ThreadId)) ||
            !AuditMetadata.IsSafeStableIdentifier(captured.SourceProvenance) || !AuditMetadata.IsSafeStableIdentifier(captured.DerivationKernelVersion) ||
            !AuditMetadata.IsSafeStableIdentifier(captured.RedactionState) || !AuditMetadata.IsSafeStableIdentifier(captured.RetentionClass))
        {
            throw new InvalidDataException("invalid-capture-scope");
        }

        bool usable = captured.IntakeOutcomeState == MailboxIntakeOutcomeState.Captured &&
            captured.RedactionState is not ("redacted" or "tombstoned");
        capture = captured;
        return new(tenantId, intakeId, item.SequenceNumber, item.MessageId!, captured.SourceProvenance, captured.DerivationKernelVersion,
            captured.SchemaVersion, MailboxAssociationContextView.CurrentSchema, MailboxAssociationContextView.CurrentDerivation,
            captured.RedactionState, captured.RetentionClass, SafeCorrelation(item.CorrelationId), usable ? "current" : "unavailable",
            Convert.ToHexString(SHA256.HashData(item.Payload)), usable ? captured.MailboxId : string.Empty,
            usable ? captured.ConversationId : string.Empty, usable ? captured.ThreadId : null);
    }

    /// <summary>Reduces correlation to a bounded token that cannot contain mailbox addresses or paths.</summary>
    public static string SafeCorrelation(string? value)
        => value is { Length: <= 64 } && value.All(static character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
            ? AuditMetadata.SafeOptionalToken(value) ?? "unavailable" : "unavailable";

    private static bool BoundedReference(string? value) => value is { Length: > 0 and <= 512 }
        && !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);
}
