using Hexalith.ChatBot.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Adapters.Projects;

/// <summary>Requests owner corroboration for exact tenant-scoped association evidence.</summary>
/// <param name="TenantId">The authenticated tenant.</param>
/// <param name="SourceConversationId">The verified capture's conversation identifier.</param>
/// <param name="SourceThreadId">The verified capture's optional thread identifier.</param>
/// <param name="Signals">The exact evidence permitted to contribute to the lookup.</param>
/// <param name="CorrelationId">The request correlation identifier.</param>
/// <param name="CheckConversationAmbiguity">Whether to check the conversation even when no thread evidence was nominated.</param>
internal sealed record ProjectDirectoryAssociationRequest(
    string TenantId,
    string SourceConversationId,
    string? SourceThreadId,
    IReadOnlyList<AssociationDeterministicSignal> Signals,
    string CorrelationId,
    bool CheckConversationAmbiguity = false);
