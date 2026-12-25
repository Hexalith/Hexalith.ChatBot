using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Projections;

namespace Hexalith.ChatBot.Server.Tests.Association.Scoring;

/// <summary>Exercises partial writes and captures the correction generation used for invalidation.</summary>
internal sealed class CorrectionEffectRecorder : ICorrectionLearnedSignalStore, IAiActionProposalInvalidationCoordinator
{
    private readonly InMemoryCorrectionLearnedSignalStore _store = new();

    /// <summary>Simulates a synchronous gateway error before invalidation is accepted.</summary>
    internal bool FailInvalidation { get; set; }

    /// <summary>Fails the next signal write, leaving the saved association in place.</summary>
    internal bool FailNextWrite { get; set; }

    /// <summary>Distinct identities submitted to the idempotent invalidation owner.</summary>
    internal HashSet<(string? Id, long Version)> Invalidations { get; } = [];

    /// <inheritdoc />
    public Task InvalidateAsync(AssociationCandidateView correctedAssociation, CancellationToken cancellationToken = default)
    {
        if (FailInvalidation) { throw new IOException("Invalidation unavailable"); }
        Invalidations.Add((correctedAssociation.CorrectionId, correctedAssociation.SourceVersion));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask RecordAsync(CorrectionLearnedSignalRecord record, CancellationToken cancellationToken = default)
    {
        if (FailNextWrite)
        {
            FailNextWrite = false;
            throw new IOException("Signal write unavailable");
        }
        return _store.RecordAsync(record, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<CorrectionLearnedSignalRecord>> FindMatchingAsync(
        string tenantId, string sourceMailboxId, string? sourceThreadId, CancellationToken cancellationToken = default)
        => _store.FindMatchingAsync(tenantId, sourceMailboxId, sourceThreadId, cancellationToken);
}
