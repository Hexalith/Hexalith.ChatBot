using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Association.Scoring;

namespace Hexalith.ChatBot.Server.Adapters.Projects;

internal interface IProjectDirectory
{
    /// <summary>Returns current active Project IDs for independent correction authority checks.</summary>
    ValueTask<IReadOnlyList<string>> ListCorrectionTargetsAsync(
        string tenantId, string correlationId, CancellationToken cancellationToken = default)
        => ValueTask.FromResult<IReadOnlyList<string>>([]);

    ValueTask<ProjectDirectoryAssociationResult> FindAuthorizedCandidatesAsync(
        ProjectDirectoryAssociationRequest request,
        CancellationToken cancellationToken = default);
}
