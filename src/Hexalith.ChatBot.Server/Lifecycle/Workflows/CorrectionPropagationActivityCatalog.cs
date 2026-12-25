using Hexalith.ChatBot.Server.Association;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal sealed class CorrectionPropagationActivityCatalog(IEnumerable<ICorrectionPropagationStoreActivity> activities)
    : ICorrectionPropagationActivityCatalog
{
    private readonly IReadOnlyDictionary<string, ICorrectionPropagationStoreActivity> _activities =
        activities.Where(static activity => activity.ActorId is null)
            .ToDictionary(static activity => activity.StoreKey, StringComparer.Ordinal);

    private readonly IReadOnlyDictionary<(string Kind, string? Actor), ICorrectionPropagationStoreActivity> _owners =
        activities.Where(static activity => activity.ActorId is not null)
            .ToDictionary(static activity => (activity.StoreKey, activity.ActorId));

    public IReadOnlyList<string> Scope => _activities.ContainsKey(CorrectionPropagationStoreKeys.VectorReindex)
        ? CorrectionPropagationStoreKeys.RequiredM2
        : CorrectionPropagationStoreKeys.RequiredM0;

    public CorrectionPropagationScope SloScope => _activities.ContainsKey(CorrectionPropagationStoreKeys.VectorReindex) ||
        _owners.Keys.Any(static registration => registration.Kind == CorrectionPropagationStoreKeys.VectorReindex)
        ? CorrectionPropagationScope.M2
        : CorrectionPropagationScope.M0M1;

    public bool IsReady => Scope.All(_activities.ContainsKey);

    /// <inheritdoc/>
    public bool TryGet(CorrectionImpactItem item, out ICorrectionPropagationStoreActivity activity)
        => _owners.TryGetValue((item.Kind, item.ActorId), out activity!);

    public bool TryGet(string storeKey, out ICorrectionPropagationStoreActivity activity)
        => _activities.TryGetValue(storeKey, out activity!);
}
