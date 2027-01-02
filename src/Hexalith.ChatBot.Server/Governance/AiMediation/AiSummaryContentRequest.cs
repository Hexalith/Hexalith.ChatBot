namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Authorized read request for optional AI summary content and field-level visibility evaluation.
/// </summary>
/// <param name="TenantId">Trusted tenant identifier.</param>
/// <param name="ProjectId">Authorized project identifier.</param>
/// <param name="ItemId">Conversation item identifier.</param>
/// <param name="ProposalId">Optional proposal identifier.</param>
/// <param name="OperationId">Optional operation identifier.</param>
/// <param name="ActorId">Authenticated viewer actor identifier.</param>
/// <param name="ActorClass">Authenticated viewer actor class.</param>
/// <param name="HasModelDetailAuthority">Whether the viewer is authorized to see model/provider identifiers and versions.</param>
/// <param name="HasGeneratedFieldAuthority">Whether the viewer is authorized to see generated summary text.</param>
/// <param name="SourceEvidenceIds">Candidate source evidence IDs referenced by the AI entry.</param>
/// <param name="DeniedSourceIds">Source evidence IDs already denied by association/intake authorization.</param>
internal sealed record AiSummaryContentRequest(
    string TenantId,
    string ProjectId,
    string ItemId,
    string? ProposalId,
    string? OperationId,
    string ActorId,
    string ActorClass,
    bool HasModelDetailAuthority,
    bool HasGeneratedFieldAuthority,
    IReadOnlyList<string> SourceEvidenceIds,
    IReadOnlySet<string> DeniedSourceIds);
