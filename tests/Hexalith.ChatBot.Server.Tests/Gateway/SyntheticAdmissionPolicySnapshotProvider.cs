using Hexalith.ChatBot.Server.Governance.AiMediation;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Supplies explicitly synthetic evidence for admission regression tests.</summary>
/// <param name="snapshot">The synthetic snapshot, when available.</param>
/// <param name="failure">An optional fixture dependency failure.</param>
internal sealed class SyntheticAdmissionPolicySnapshotProvider(TenantAiPolicySnapshot? snapshot, Exception? failure = null) : ITenantAiPolicySnapshotProvider
{
    /// <summary>Gets the number of evidence reads, proving admission reached policy resolution.</summary>
    public int ReadCount { get; private set; }

    /// <summary>Returns the fixture evidence without granting production policy availability.</summary>
    public ValueTask<TenantAiPolicySnapshot?> TryGetAsync(string tenantId, string projectId, string? requestedPolicySnapshotId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReadCount++;
        return failure is null ? ValueTask.FromResult(snapshot) : throw failure;
    }
}
