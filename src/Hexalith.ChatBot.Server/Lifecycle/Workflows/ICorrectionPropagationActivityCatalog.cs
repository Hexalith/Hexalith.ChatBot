using Hexalith.ChatBot.Server.Association;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal interface ICorrectionPropagationActivityCatalog
{
    IReadOnlyList<string> Scope { get; }

    CorrectionPropagationScope SloScope { get; }

    bool IsReady { get; }

    /// <summary>Finds the adapter mapped to this exact family and owner service.</summary>
    bool TryGet(CorrectionImpactItem item, out ICorrectionPropagationStoreActivity activity);

    bool TryGet(string storeKey, out ICorrectionPropagationStoreActivity activity);
}
