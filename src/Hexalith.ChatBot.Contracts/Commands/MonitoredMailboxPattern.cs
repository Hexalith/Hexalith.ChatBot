using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Commands;

public sealed record MonitoredMailboxPattern(
    string MailboxId,
    string SourceContext,
    string ProviderConnectionRef,
    bool IsEnabled,
    string PatternRef,
    MailboxParticipationMode? ParticipationMode = null,
    IReadOnlyList<string>? MonitoredFolders = null,
    IReadOnlyList<string>? MonitoredEventKinds = null,
    string? PolicySnapshotVersion = null);
