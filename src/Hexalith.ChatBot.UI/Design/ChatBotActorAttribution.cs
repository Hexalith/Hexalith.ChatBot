namespace Hexalith.ChatBot.UI.Design;

/// <summary>
/// Resolves governed actor categories, immutable origins, and non-authoritative postures from conversation
/// wire tokens so human, external, mailbox, service client, worker, UI/API, CLI, MCP, AI, and system entries
/// keep distinct attribution without implying Project authority.
/// </summary>
public static class ChatBotActorAttribution
{
    /// <summary>Resolves the governed <see cref="ChatBotActorCategory"/> for a conversation entry.</summary>
    /// <param name="actorKind">The conversation item actor kind name or wire token.</param>
    /// <param name="surfaceOrigin">Optional immutable surface origin token (<c>ui</c>, <c>api</c>, <c>cli</c>, <c>mcp</c>, <c>worker</c>, <c>service</c>, <c>system</c>).</param>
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
                case "UiApi":
                case "ui-api":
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
                case "SystemProcess":
                case "system-process":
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

    /// <summary>Resolves the canonical immutable origin token for visible badge attribution.</summary>
    /// <param name="actorKind">The conversation item actor kind name or wire token.</param>
    /// <param name="participantOrigin">Optional explicit participant origin token.</param>
    /// <param name="surfaceOrigin">Optional immutable surface origin token.</param>
    /// <param name="sourceProvenance">Optional source provenance token.</param>
    /// <returns>A canonical origin token (<c>ui-api</c>, <c>mailbox</c>, <c>worker</c>, <c>service-client</c>, <c>cli</c>, <c>mcp</c>, <c>ai-actor</c>, <c>system-process</c>, or <c>external-party</c>).</returns>
    public static string ResolveOriginToken(
        string? actorKind,
        string? participantOrigin = null,
        string? surfaceOrigin = null,
        string? sourceProvenance = null)
    {
        if (NormalizeOrigin(participantOrigin) is { } explicitOrigin)
        {
            return explicitOrigin;
        }

        if (NormalizeOrigin(surfaceOrigin) is { } explicitSurface)
        {
            return explicitSurface;
        }

        if (!string.IsNullOrWhiteSpace(actorKind))
        {
            switch (actorKind.Trim())
            {
                case "UiApi":
                case "ui-api":
                case "HumanUser":
                case "human-user":
                    return "ui-api";
                case "Cli":
                case "cli":
                    return "cli";
                case "Mcp":
                case "mcp":
                    return "mcp";
                case "ServiceClient":
                case "service-client":
                    return "service-client";
                case "BackgroundWorker":
                case "background-worker":
                    return "worker";
                case "SystemProcess":
                case "system-process":
                case "SystemDecision":
                case "system-decision":
                case "ApprovalSystem":
                case "approval-system":
                case "SystemStatus":
                case "system-status":
                    return "system-process";
                case "AiActor":
                case "ai-actor":
                    return "ai-actor";
                case "Mailbox":
                case "mailbox":
                case "MailboxAttachment":
                case "mailbox-attachment":
                    return "mailbox";
                case "InternalParticipant":
                case "internal-participant":
                    return IsMailboxProvenance(sourceProvenance)
                        ? "mailbox"
                        : IsUiComposerProvenance(sourceProvenance)
                            ? "ui-api"
                            : "ui-api";
                case "ExternalParticipant":
                case "external-participant":
                case "UnresolvedParticipant":
                case "unresolved-participant":
                case "RestrictedParticipant":
                case "restricted-participant":
                    return IsMailboxProvenance(sourceProvenance)
                        ? "mailbox"
                        : "external-party";
            }
        }

        if (IsMailboxProvenance(sourceProvenance))
        {
            return "mailbox";
        }

        if (IsUiComposerProvenance(sourceProvenance))
        {
            return "ui-api";
        }

        return "system-process";
    }

    /// <summary>
    /// Resolves a non-authoritative posture token when the attributed actor must never imply Project authority.
    /// Returns <see langword="null"/> only when no non-authoritative disclaimer is needed.
    /// </summary>
    public static string? ResolveAuthorityPostureToken(
        string? actorKind,
        ChatBotActorCategory category,
        string? explicitPosture = null,
        bool isExternalSender = false)
    {
        if (!string.IsNullOrWhiteSpace(explicitPosture))
        {
            string normalized = explicitPosture.Trim().ToLowerInvariant();
            if (normalized is "resolved-party")
            {
                return null;
            }

            return normalized;
        }

        if (isExternalSender || category == ChatBotActorCategory.ExternalParty)
        {
            return actorKind?.Trim() switch
            {
                "UnresolvedParticipant" or "unresolved-participant" => "unresolved-no-authority",
                "RestrictedParticipant" or "restricted-participant" => "restricted-no-authority",
                _ => "non-authoritative-external",
            };
        }

        return category switch
        {
            ChatBotActorCategory.ServiceClient => "non-authoritative-service",
            ChatBotActorCategory.AiActor => "non-authoritative-ai",
            _ => null,
        };
    }

    private static bool IsMailboxProvenance(string? sourceProvenance)
        => string.Equals(sourceProvenance, "m365-mailbox-intake", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(sourceProvenance, "M365MailboxIntake", StringComparison.OrdinalIgnoreCase);

    private static bool IsUiComposerProvenance(string? sourceProvenance)
        => string.Equals(sourceProvenance, "ui-composer", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(sourceProvenance, "UiComposer", StringComparison.OrdinalIgnoreCase);

    private static string? NormalizeOrigin(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "ui" or "api" or "ui-api" or "ui-composer" or "uicomposer" => "ui-api",
            "mailbox" or "m365-mailbox-intake" or "m365mailboxintake" => "mailbox",
            "worker" or "background-worker" => "worker",
            "service" or "service-client" => "service-client",
            "cli" => "cli",
            "mcp" => "mcp",
            "ai" or "ai-actor" => "ai-actor",
            "system" or "system-process" or "workflow" => "system-process",
            "external" or "external-party" => "external-party",
            _ => null,
        };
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
            "worker" or "background-worker" or "system" or "system-process" or "workflow" => ChatBotActorCategory.BackgroundWorker,
            "ai" or "ai-actor" => ChatBotActorCategory.AiActor,
            "mailbox" => ChatBotActorCategory.MailboxEvent,
            "ui" or "api" or "ui-api" => ChatBotActorCategory.HumanUser,
            _ => null,
        };
    }
}
