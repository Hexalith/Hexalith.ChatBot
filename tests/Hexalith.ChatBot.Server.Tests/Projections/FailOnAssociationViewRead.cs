using Hexalith.ChatBot.Server.Projections;

namespace Hexalith.ChatBot.Server.Tests.Projections;

/// <summary>Exposes a seeded view only during the explicitly authorized phase of a test.</summary>
internal sealed class FailOnAssociationViewRead(AssociationCandidateView ownerView) : IAssociationProjectionStore
{
    internal bool PermitOwnerReads { get; set; }
    internal int Reads { get; private set; }
    internal int Writes { get; private set; }

    /// <inheritdoc />
    public Task<IReadOnlyList<ProjectCorrectionBlock>> ListByProjectAsync(
        string tenantId, string projectId, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("The protected project index must not be read.");

    /// <inheritdoc />
    public Task<AssociationCandidateView?> GetAsync(string tenantId, string associationId, CancellationToken cancellationToken = default)
    {
        Reads++;
        if (!PermitOwnerReads || tenantId != ownerView.TenantId || associationId != ownerView.AssociationId)
        {
            throw new InvalidOperationException("The protected association projection must not be read.");
        }

        return Task.FromResult<AssociationCandidateView?>(ownerView);
    }

    /// <inheritdoc />
    public Task SaveAsync(AssociationCandidateView view, CancellationToken cancellationToken = default)
    {
        Writes++;
        throw new InvalidOperationException("A read must never write the association projection.");
    }
}
