using System.Text.Json.Serialization;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>One immutable obligation, outstanding until a matching owner outcome is folded.</summary>
/// <param name="ItemId">Stable tenant and correction scoped obligation identifier.</param>
/// <param name="Kind">Derived store, owner resource or effect family.</param>
/// <param name="Owner">Context retaining mutation authority.</param>
/// <param name="ResourceId">Bounded owner resource or effect reference.</param>
/// <param name="SourceVersion">Predecessor or affected resource version.</param>
/// <param name="EffectDigest">Immutable evidence for a potentially irreversible effect.</param>
/// <param name="RequiredOutcome">Rebuild, repair or explicit disposition.</param>
/// <param name="ActorId">Sole mapped actor permitted to report completion.</param>
public sealed record CorrectionImpactItem(string ItemId, string Kind, string Owner, string ResourceId,
    long SourceVersion, string? EffectDigest, string RequiredOutcome, string ActorId)
{
    /// <summary>Preserves the named store activity keys and distinguishes individual owner resources.</summary>
    [JsonIgnore]
    public string StoreKey => CorrectionPropagationStoreKeys.RequiredM2Set.Contains(Kind) ? Kind : ItemId;

    /// <summary>Derives the identity from the frozen facts, independently of order and attempt number.</summary>
    internal string Identity(string tenantId, string correctionId)
        => AssociationRoutingAudit.Digest(new
        {
            tenantId, correctionId, Kind, Owner, ResourceId, SourceVersion, EffectDigest, RequiredOutcome,
        });
}
