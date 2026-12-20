using Hexalith.ChatBot.Client.Generated;

namespace Hexalith.ChatBot.Server.Gateway.Idempotency;

internal sealed record CoarseIdempotencyDecision(
    CoarseIdempotencyDecisionKind Kind,
    CoarseIdempotencyMetadata Metadata,
    CommandSubmissionResponse? PriorOutcome,
    string? OriginalCommandId = null,
    string? OriginalDigest = null,
    string? OriginalRequester = null,
    string? ResourceProjectId = null,
    bool? IsHumanUi = null,
    bool IdentityCollision = false,
    string? IntakeId = null,
    IReadOnlyList<string>? VerifiedDecisionProjects = null,
    bool Pending = false,
    string? OriginalCommandType = null,
    string? OriginalAssociationId = null,
    bool SameCoarseKey = true)
{
    /// <summary>Claims an authorized replay identity. Returns a competing result if the claim lost the race.</summary>
    internal Func<Func<bool>?, CancellationToken, ValueTask<CoarseIdempotencyDecision?>>? ClaimReplayIdentityAsync { get; init; }

    public static CoarseIdempotencyDecision Proceed(CoarseIdempotencyMetadata metadata)
        => new(CoarseIdempotencyDecisionKind.Proceed, metadata, null);

    public static CoarseIdempotencyDecision ReplayPriorOutcome(
        CoarseIdempotencyMetadata metadata,
        CommandSubmissionResponse priorOutcome,
        CoarseIdempotencyRecord? original = null)
        => FromOriginal(CoarseIdempotencyDecisionKind.ReplayPriorOutcome, metadata, priorOutcome, original, false);

    public static CoarseIdempotencyDecision Conflict(CoarseIdempotencyMetadata metadata,
        CoarseIdempotencyRecord? original = null, bool identityCollision = false)
        => FromOriginal(CoarseIdempotencyDecisionKind.Conflict, metadata, null, original, identityCollision);

    private static CoarseIdempotencyDecision FromOriginal(CoarseIdempotencyDecisionKind kind,
        CoarseIdempotencyMetadata metadata, CommandSubmissionResponse? outcome, CoarseIdempotencyRecord? original, bool identityCollision)
        => original is null || !CompatibleOperationClass(original.OperationClass, metadata.OperationClass) ||
            !identityCollision && original.CoarseKeyHash != metadata.CoarseKeyHash &&
            original.OperationClass != CoarseIdempotencyOperationClass.Correction.Code
            ? new(kind, metadata, outcome)
            : new(kind, metadata, outcome, original.CommandId, original.CanonicalEquivalenceHash, original.RequesterId,
                original.ResourceProjectId, original.IsHumanUi, identityCollision, original.IntakeId,
                original.VerifiedDecisionProjects, original.PriorOutcome is null && outcome is null, original.CommandType,
                original.AssociationId, original.CoarseKeyHash == metadata.CoarseKeyHash);

    private static bool CompatibleOperationClass(string originalClass, string requestClass)
        => originalClass == requestClass ||
            originalClass is "association-decision" or "correction" &&
            requestClass is "association-decision" or "correction";

    public static CoarseIdempotencyDecision RecoveryPending(CoarseIdempotencyMetadata metadata)
        => new(CoarseIdempotencyDecisionKind.RecoveryPending, metadata, null);
}
