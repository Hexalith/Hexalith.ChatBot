namespace Hexalith.ChatBot.UI.Design;

/// <summary>
/// Resolves governed actor categories from conversation wire tokens and surface origins so human,
/// external, mailbox, service client, worker, CLI, MCP, AI, and system entries keep distinct attribution.
/// </summary>
public static class ChatBotActorAttribution
{
    /// <summary>Resolves the governed <see cref="ChatBotActorCategory"/> for a conversation entry.</summary>
    /// <param name="actorKind">The conversation item actor kind name or wire token.</param>
    /// <param name="surfaceOrigin">Optional immutable surface origin token (<c>ui</c>, <c>cli</c>, <c>mcp</c>, <c>worker</c>, <c>service</c>).</param>
    /// <param name="isExternalSender">Whether the entry originated from an external party posture.</param>
    /// <param name="defaultCategory">Fallback category when the actor kind is unrecognized.</param>
    /// <returns>The resolved <see cref="ChatBotActorCategory"/>.</returns>
    public static ChatBotActorCategory ResolveCategory(
        string? actorKind,
        string? surfaceOrigin = null,
        bool isExternalSender = false,
        ChatBotActorCategory defaultCategory = ChatBotActorCategory.MailboxEvent)
    {
        if (!string.IsNullOrWhiteSpace(actorKind))
        {
            switch (actorKind.Trim())
            {
                case "HumanUser":
                case "human-user":
                case "InternalParticipant":
                case "internal-participant":
                    return ChatBotActorCategory.HumanUser;
                case "ExternalParticipant":
                case "external-participant":
                case "UnresolvedParticipant":
                case "unresolved-participant":
                case "RestrictedParticipant":
                case "restricted-participant":
                    return ChatBotActorCategory.ExternalParty;
                case "ServiceClient":
                case "service-client":
                    return ChatBotActorCategory.ServiceClient;
                case "AiActor":
                case "ai-actor":
                    return ChatBotActorCategory.AiActor;
                case "Cli":
                case "cli":
                    return ChatBotActorCategory.Cli;
                case "Mcp":
                case "mcp":
                    return ChatBotActorCategory.Mcp;
                case "BackgroundWorker":
                case "background-worker":
                case "SystemDecision":
                case "system-decision":
                case "ApprovalSystem":
                case "approval-system":
                case "SystemStatus":
                case "system-status":
                    return ResolveSurfaceOrigin(surfaceOrigin) ?? ChatBotActorCategory.BackgroundWorker;
                case "Mailbox":
                case "mailbox":
                case "MailboxAttachment":
                case "mailbox-attachment":
                    return isExternalSender
                        ? ChatBotActorCategory.ExternalParty
                        : ChatBotActorCategory.MailboxEvent;
            }
        }

        return ResolveSurfaceOrigin(surfaceOrigin) ?? (isExternalSender ? ChatBotActorCategory.ExternalParty : defaultCategory);
    }

    private static ChatBotActorCategory? ResolveSurfaceOrigin(string? surfaceOrigin)
    {
        if (string.IsNullOrWhiteSpace(surfaceOrigin))
        {
            return null;
        }

        return surfaceOrigin.Trim().ToLowerInvariant() switch
        {
            "cli" => ChatBotActorCategory.Cli,
            "mcp" => ChatBotActorCategory.Mcp,
            "service" or "service-client" => ChatBotActorCategory.ServiceClient,
            "worker" or "background-worker" => ChatBotActorCategory.BackgroundWorker,
            "ai" or "ai-actor" => ChatBotActorCategory.AiActor,
            "mailbox" => ChatBotActorCategory.MailboxEvent,
            _ => null,
        };
    }
}
