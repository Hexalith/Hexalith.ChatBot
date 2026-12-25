namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal interface ICorrectionPropagationStoreActivity
{
    string StoreKey { get; }

    /// <summary>
    /// Gets the mapped owner service. Only this service can conditionally rebuild the exact resource
    /// and submit its own authenticated, audited receipt. Legacy activities have no such authority.
    /// </summary>
    string? ActorId => null;

    ValueTask<CorrectionPropagationActivityResult> InvalidateAndRebuildAsync(
        CorrectionPropagationActivityRequest request,
        CancellationToken cancellationToken);
}
