namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>One correction obligation without private resource references or actor identities.</summary>
/// <param name="ItemId">Opaque identity within this correction.</param>
/// <param name="Kind">Derived store, owner record or effect category.</param>
/// <param name="Owner">Context responsible for the outcome.</param>
/// <param name="SourceVersion">Version of the affected record or predecessor.</param>
/// <param name="RequiredOutcome">Rebuild, repair or explicit disposition.</param>
/// <param name="State">Outstanding or the latest outcome. Failed attempts leave the obligation open.</param>
/// <param name="Attempts">Committed attempts in stream order, including failures.</param>
public sealed record AssociationCorrectionItem(
    string ItemId,
    string Kind,
    string Owner,
    long SourceVersion,
    string RequiredOutcome,
    string State,
    IReadOnlyList<AssociationCorrectionAttempt> Attempts);
