namespace Hexalith.ChatBot.Server.Adapters.Projects;

internal sealed class UnavailableProjectDirectory : IProjectDirectory
{
    public ValueTask<ProjectDirectoryAssociationResult> FindAuthorizedCandidatesAsync(
        ProjectDirectoryAssociationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        return ValueTask.FromResult(ProjectDirectoryAssociationResult.Unavailable());
    }
}
