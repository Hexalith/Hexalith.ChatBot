namespace Hexalith.ChatBot.Server.Queries;

/// <summary>
/// Authorized read query payload for inspecting an immutable captured mailbox source record (R10).
/// </summary>
/// <param name="IntakeId">Canonical uppercase ULID of the captured mailbox source record.</param>
/// <param name="TaskId">Optional opaque task identifier for correlation.</param>
internal sealed record MailboxSourceRecordQuery(string IntakeId, string? TaskId = null);
