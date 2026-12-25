using Hexalith.ChatBot.Server.Association;

namespace Hexalith.ChatBot.Server.Operations;

public sealed record CorrectionPropagationStoreAcknowledgement(
    string StoreKey,
    long SourceVersion,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    string Outcome,
    string? FailureReasonCode,
    string RedactionState,
    string RetentionClass,
    string SchemaVersion)
{
    /// <summary>Evidence submitted on the most recent attempt for this item.</summary>
    public CorrectionImpactProof? ImpactProof { get; init; }

    /// <summary>Whether the owner completed its frozen obligation.</summary>
    public bool IsSuccessful => Outcome is "success" or "contained" or "compensation-required" or "cannot-repair";
}
